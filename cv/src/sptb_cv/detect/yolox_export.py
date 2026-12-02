"""Pure-PyTorch Apache-2.0 YOLOX (CSPDarknet + YOLOPAFPN + YOLOXHead) ONNX exporter.

Implements the Megvii-BaseDetection/YOLOX inference architecture (Apache-2.0) directly in PyTorch
with zero third-party GPL/AGPL dependencies so official `.pth` weights load with `strict=True`.
"""

from __future__ import annotations

from pathlib import Path
from typing import Literal

import torch
from torch import Tensor, nn

YOLOX_VARIANTS: dict[str, tuple[float, float]] = {
    "yolox-s": (0.33, 0.50),
    "yolox-m": (0.67, 0.75),
}


class BaseConv(nn.Module):
    """Conv2d -> BatchNorm2d(eps=1e-3) -> SiLU."""

    def __init__(
        self,
        in_channels: int,
        out_channels: int,
        ksize: int,
        stride: int,
        groups: int = 1,
        bias: bool = False,
    ) -> None:
        super().__init__()
        pad = (ksize - 1) // 2
        self.conv = nn.Conv2d(
            in_channels,
            out_channels,
            kernel_size=ksize,
            stride=stride,
            padding=pad,
            groups=groups,
            bias=bias,
        )
        self.bn = nn.BatchNorm2d(out_channels, eps=1e-3, momentum=0.03)
        self.act = nn.SiLU(inplace=True)

    def forward(self, x: Tensor) -> Tensor:
        return self.act(self.bn(self.conv(x)))


class Focus(nn.Module):
    """Focus width/height space-to-depth stem."""

    def __init__(self, in_channels: int, out_channels: int, ksize: int = 1, stride: int = 1) -> None:
        super().__init__()
        self.conv = BaseConv(in_channels * 4, out_channels, ksize, stride)

    def forward(self, x: Tensor) -> Tensor:
        patch_tl = x[..., ::2, ::2]
        patch_tr = x[..., ::2, 1::2]
        patch_bl = x[..., 1::2, ::2]
        patch_br = x[..., 1::2, 1::2]
        # Official Focus concat order: tl, bl, tr, br
        return self.conv(torch.cat((patch_tl, patch_bl, patch_tr, patch_br), dim=1))


class Bottleneck(nn.Module):
    """Standard CSP bottleneck block."""

    def __init__(
        self,
        in_channels: int,
        out_channels: int,
        shortcut: bool = True,
        expansion: float = 0.5,
    ) -> None:
        super().__init__()
        hidden = int(out_channels * expansion)
        self.conv1 = BaseConv(in_channels, hidden, 1, stride=1)
        self.conv2 = BaseConv(hidden, out_channels, 3, stride=1)
        self.use_add = shortcut and in_channels == out_channels

    def forward(self, x: Tensor) -> Tensor:
        y = self.conv2(self.conv1(x))
        return x + y if self.use_add else y


class SPPBottleneck(nn.Module):
    """Spatial pyramid pooling block used in dark5."""

    def __init__(
        self,
        in_channels: int,
        out_channels: int,
        kernel_sizes: tuple[int, ...] = (5, 9, 13),
    ) -> None:
        super().__init__()
        hidden = in_channels // 2
        self.conv1 = BaseConv(in_channels, hidden, 1, stride=1)
        self.m = nn.ModuleList(
            [nn.MaxPool2d(kernel_size=k, stride=1, padding=k // 2) for k in kernel_sizes]
        )
        self.conv2 = BaseConv(hidden * (len(kernel_sizes) + 1), out_channels, 1, stride=1)

    def forward(self, x: Tensor) -> Tensor:
        x = self.conv1(x)
        x = torch.cat([x] + [pool(x) for pool in self.m], dim=1)
        return self.conv2(x)


class CSPLayer(nn.Module):
    """Cross Stage Partial layer with 3 convolutions."""

    def __init__(
        self,
        in_channels: int,
        out_channels: int,
        n: int = 1,
        shortcut: bool = True,
        expansion: float = 0.5,
    ) -> None:
        super().__init__()
        hidden = int(out_channels * expansion)
        self.conv1 = BaseConv(in_channels, hidden, 1, stride=1)
        self.conv2 = BaseConv(in_channels, hidden, 1, stride=1)
        self.conv3 = BaseConv(2 * hidden, out_channels, 1, stride=1)
        self.m = nn.Sequential(
            *[Bottleneck(hidden, hidden, shortcut=shortcut, expansion=1.0) for _ in range(n)]
        )

    def forward(self, x: Tensor) -> Tensor:
        x1 = self.m(self.conv1(x))
        x2 = self.conv2(x)
        return self.conv3(torch.cat((x1, x2), dim=1))


class CSPDarknet(nn.Module):
    """YOLOX CSPDarknet backbone."""

    def __init__(self, dep_mul: float, wid_mul: float) -> None:
        super().__init__()
        base_ch = int(wid_mul * 64)
        base_dep = max(round(dep_mul * 3), 1)

        self.stem = Focus(3, base_ch, ksize=3)
        self.dark2 = nn.Sequential(
            BaseConv(base_ch, base_ch * 2, 3, 2),
            CSPLayer(base_ch * 2, base_ch * 2, n=base_dep),
        )
        self.dark3 = nn.Sequential(
            BaseConv(base_ch * 2, base_ch * 4, 3, 2),
            CSPLayer(base_ch * 4, base_ch * 4, n=base_dep * 3),
        )
        self.dark4 = nn.Sequential(
            BaseConv(base_ch * 4, base_ch * 8, 3, 2),
            CSPLayer(base_ch * 8, base_ch * 8, n=base_dep * 3),
        )
        self.dark5 = nn.Sequential(
            BaseConv(base_ch * 8, base_ch * 16, 3, 2),
            SPPBottleneck(base_ch * 16, base_ch * 16),
            CSPLayer(base_ch * 16, base_ch * 16, n=base_dep, shortcut=False),
        )

    def forward(self, x: Tensor) -> tuple[Tensor, Tensor, Tensor]:
        x = self.stem(x)
        x = self.dark2(x)
        dark3 = self.dark3(x)
        dark4 = self.dark4(dark3)
        dark5 = self.dark5(dark4)
        return dark3, dark4, dark5


class YOLOPAFPN(nn.Module):
    """YOLOX Path Aggregation Feature Pyramid Network."""

    def __init__(
        self,
        depth: float,
        width: float,
        in_channels: tuple[int, int, int] = (256, 512, 1024),
    ) -> None:
        super().__init__()
        self.backbone = CSPDarknet(depth, width)
        self.upsample = nn.Upsample(scale_factor=2, mode="nearest")

        c3, c4, c5 = (int(ch * width) for ch in in_channels)
        n_csp = round(3 * depth)

        self.lateral_conv0 = BaseConv(c5, c4, 1, 1)
        self.C3_p4 = CSPLayer(2 * c4, c4, n_csp, shortcut=False)

        self.reduce_conv1 = BaseConv(c4, c3, 1, 1)
        self.C3_p3 = CSPLayer(2 * c3, c3, n_csp, shortcut=False)

        self.bu_conv2 = BaseConv(c3, c3, 3, 2)
        self.C3_n3 = CSPLayer(2 * c3, c4, n_csp, shortcut=False)

        self.bu_conv1 = BaseConv(c4, c4, 3, 2)
        self.C3_n4 = CSPLayer(2 * c4, c5, n_csp, shortcut=False)

    def forward(self, x: Tensor) -> tuple[Tensor, Tensor, Tensor]:
        x2, x1, x0 = self.backbone(x)

        fpn_out0 = self.lateral_conv0(x0)
        f_out0 = torch.cat([self.upsample(fpn_out0), x1], dim=1)
        f_out0 = self.C3_p4(f_out0)

        fpn_out1 = self.reduce_conv1(f_out0)
        f_out1 = torch.cat([self.upsample(fpn_out1), x2], dim=1)
        pan_out2 = self.C3_p3(f_out1)

        p_out1 = self.bu_conv2(pan_out2)
        p_out1 = torch.cat([p_out1, fpn_out1], dim=1)
        pan_out1 = self.C3_n3(p_out1)

        p_out0 = self.bu_conv1(pan_out1)
        p_out0 = torch.cat([p_out0, fpn_out0], dim=1)
        pan_out0 = self.C3_n4(p_out0)

        return pan_out2, pan_out1, pan_out0


class YOLOXHead(nn.Module):
    """YOLOX decoupled detection head with inference box decoding."""

    def __init__(
        self,
        num_classes: int = 80,
        width: float = 1.0,
        strides: tuple[int, int, int] = (8, 16, 32),
        in_channels: tuple[int, int, int] = (256, 512, 1024),
    ) -> None:
        super().__init__()
        self.num_classes = num_classes
        self.strides = strides
        mid_ch = int(256 * width)

        self.stems = nn.ModuleList()
        self.cls_convs = nn.ModuleList()
        self.reg_convs = nn.ModuleList()
        self.cls_preds = nn.ModuleList()
        self.reg_preds = nn.ModuleList()
        self.obj_preds = nn.ModuleList()

        for ch in in_channels:
            in_ch = int(ch * width)
            self.stems.append(BaseConv(in_ch, mid_ch, ksize=1, stride=1))
            self.cls_convs.append(
                nn.Sequential(
                    BaseConv(mid_ch, mid_ch, ksize=3, stride=1),
                    BaseConv(mid_ch, mid_ch, ksize=3, stride=1),
                )
            )
            self.reg_convs.append(
                nn.Sequential(
                    BaseConv(mid_ch, mid_ch, ksize=3, stride=1),
                    BaseConv(mid_ch, mid_ch, ksize=3, stride=1),
                )
            )
            self.cls_preds.append(nn.Conv2d(mid_ch, num_classes, kernel_size=1, stride=1, padding=0))
            self.reg_preds.append(nn.Conv2d(mid_ch, 4, kernel_size=1, stride=1, padding=0))
            self.obj_preds.append(nn.Conv2d(mid_ch, 1, kernel_size=1, stride=1, padding=0))

    def forward(self, inputs: tuple[Tensor, Tensor, Tensor]) -> Tensor:
        outputs: list[Tensor] = []
        grids: list[Tensor] = []
        expanded_strides: list[Tensor] = []

        for k, x in enumerate(inputs):
            feat = self.stems[k](x)
            cls_feat = self.cls_convs[k](feat)
            reg_feat = self.reg_convs[k](feat)

            cls_out = self.cls_preds[k](cls_feat)
            reg_out = self.reg_preds[k](reg_feat)
            obj_out = self.obj_preds[k](reg_feat)

            output = torch.cat([reg_out, obj_out.sigmoid(), cls_out.sigmoid()], dim=1)
            bs, ch, h, w = output.shape
            outputs.append(output.flatten(2).permute(0, 2, 1))

            yv, xv = torch.meshgrid(
                torch.arange(h, device=x.device, dtype=x.dtype),
                torch.arange(w, device=x.device, dtype=x.dtype),
                indexing="ij",
            )
            grid = torch.stack((xv, yv), dim=2).reshape(1, h * w, 2)
            grids.append(grid)
            expanded_strides.append(
                torch.full((1, h * w, 1), float(self.strides[k]), device=x.device, dtype=x.dtype)
            )

        preds = torch.cat(outputs, dim=1)
        grid_all = torch.cat(grids, dim=1)
        stride_all = torch.cat(expanded_strides, dim=1)

        xy = (preds[..., :2] + grid_all) * stride_all
        wh = torch.exp(preds[..., 2:4]) * stride_all
        return torch.cat([xy, wh, preds[..., 4:]], dim=-1)


class YOLOXModel(nn.Module):
    """Full YOLOX detector (YOLOPAFPN + YOLOXHead)."""

    def __init__(self, depth: float, width: float, num_classes: int = 80) -> None:
        super().__init__()
        self.backbone = YOLOPAFPN(depth=depth, width=width)
        self.head = YOLOXHead(num_classes=num_classes, width=width)

    def forward(self, x: Tensor) -> Tensor:
        feats = self.backbone(x)
        return self.head(feats)


def build_yolox(variant: Literal["yolox-s", "yolox-m"], source_pth: Path) -> YOLOXModel:
    """Construct YOLOX variant and load official checkpoint weights strictly."""
    if variant not in YOLOX_VARIANTS:
        raise KeyError(f"Unsupported YOLOX variant {variant!r}; expected one of {sorted(YOLOX_VARIANTS)}")
    depth, width = YOLOX_VARIANTS[variant]
    model = YOLOXModel(depth=depth, width=width, num_classes=80)
    ckpt = torch.load(Path(source_pth), map_location="cpu", weights_only=False)
    state_dict = ckpt.get("model", ckpt)
    model.load_state_dict(state_dict, strict=True)
    model.eval()
    return model


class Uint8NhwcInput(nn.Module):
    """Takes uint8 `(B, H, W, 3)` BGR pixels and feeds `float32 (B, 3, H, W)` to YOLOX (exact: 0..255 -> float)."""

    def __init__(self, model: nn.Module) -> None:
        super().__init__()
        self.model = model

    def forward(self, x: Tensor) -> Tensor:
        return self.model(x.permute(0, 3, 1, 2).float())


def export_yolox_onnx(
    variant: Literal["yolox-s", "yolox-m"],
    source_pth: Path,
    output_onnx: Path,
    input_size: tuple[int, int] = (640, 640),
    opset: int = 11,
    dynamic_batch: bool = False,
    uint8_nhwc_input: bool = False,
) -> Path:
    """Export YOLOX PyTorch model to ONNX `(B, 3, H, W) -> (B, N, 85)`.

    `dynamic_batch=False` gives the static batch-1 model of T03; `True` makes the batch axis dynamic so all tiles of
    a frame run in one call (T13). `uint8_nhwc_input=True` makes the input uint8 `(B, H, W, 3)` (cast and
    transpose run inside the graph, on the GPU).
    """
    model = build_yolox(variant, source_pth)
    out_path = Path(output_onnx).resolve()
    out_path.parent.mkdir(parents=True, exist_ok=True)
    if uint8_nhwc_input:
        model = Uint8NhwcInput(model).eval()
        dummy = torch.zeros(1, input_size[0], input_size[1], 3, dtype=torch.uint8)
    else:
        dummy = torch.zeros(1, 3, input_size[0], input_size[1], dtype=torch.float32)

    torch.onnx.export(
        model,
        (dummy,),
        str(out_path),
        input_names=["images"],
        output_names=["output"],
        dynamic_axes={"images": {0: "batch"}, "output": {0: "batch"}} if dynamic_batch else None,
        opset_version=opset,
        export_params=True,
        do_constant_folding=True,
        dynamo=False,
    )
    return out_path

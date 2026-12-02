"""Object detection utilities, tiling, ONNX inference, and Parquet caching."""

from sptb_cv.detect.cache import (
    get_cache_path,
    load_detections_parquet,
    save_detections_parquet,
)
from sptb_cv.detect.onnx_detector import (
    DETECTOR_SPECS,
    DetectorSpec,
    OnnxPersonDetector,
    decode_rfdetr,
    decode_yolox,
    preprocess_rfdetr,
    preprocess_yolox,
)
from sptb_cv.detect.tiling import TileBox, compute_pitch_tiles, nms_xyxy

__all__ = [
    "DETECTOR_SPECS",
    "DetectorSpec",
    "OnnxPersonDetector",
    "TileBox",
    "compute_pitch_tiles",
    "decode_rfdetr",
    "decode_yolox",
    "get_cache_path",
    "load_detections_parquet",
    "nms_xyxy",
    "preprocess_rfdetr",
    "preprocess_yolox",
    "save_detections_parquet",
]

using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Analytics.Tests;

/// <summary>A pinhole camera over a flat pitch (Z = 0), built from a position and a target: a homography whose truth the tests know.</summary>
internal sealed class SyntheticCamera
{
    public const int ImageWidth = 3840;
    public const int ImageHeight = 2160;

    public const double PitchLength = 105;
    public const double PitchWidth = 68;

    private readonly double[] _m; // physical ground (Xw, Yw, 1) -> image, row-major 3x3, a right-handed world with Z up
    private readonly ImageSide _g1Side;

    /// <summary>
    /// A camera at (cx, cy, cz) in a right-handed ground frame (Z up) looking at (tx, ty) on the ground. The pitch is laid into that frame the way domain-v1 section 3 says it must appear:
    /// <paramref name="g1Side"/> Left = G1 on the left of the picture with T1 on the far (top) side; Right = the same pitch turned half a circle (G1 right, T1 near/bottom). Both keep the orientation
    /// of the map pitch to picture, so a correct labelling always has a positive determinant (a mirrored labelling is the only way to get a negative one).
    /// </summary>
    public SyntheticCamera(double cx, double cy, double cz, double tx, double ty, double focalPx, ImageSide g1Side = ImageSide.Left)
    {
        _g1Side = g1Side;
        double[] c = [cx, cy, cz];
        double[] f = Normalize([tx - cx, ty - cy, -cz]);
        var right = Normalize(Cross(f, [0, 0, 1]));
        var down = Cross(f, right);
        double[][] rows = [right, down, f];
        double[] k0 = [focalPx, 0, ImageWidth / 2.0];
        double[] k1 = [0, focalPx, ImageHeight / 2.0];
        double[] k2 = [0, 0, 1];
        double[][] k = [k0, k1, k2];
        double[][] cols = [[1, 0, 0], [0, 1, 0], [-c[0], -c[1], -c[2]]];
        _m = new double[9];
        for (var col = 0; col < 3; col++)
        {
            var rotated = rows.Select(r => Dot(r, cols[col])).ToArray();
            for (var row = 0; row < 3; row++)
            {
                _m[(row * 3) + col] = Dot(k[row], rotated);
            }
        }
    }

    /// <summary>A camera on a tall mast beside the near touchline of a 105 x 68 pitch: 40 m back from the line, 22 m up, looking at the centre spot, 1500 px focal length (the whole pitch is inside the 3840 x 2160 picture).</summary>
    public static SyntheticCamera Typical(ImageSide g1Side = ImageSide.Left) => new(52.5, 68 + 40, 22, 52.5, 34, 1500, g1Side);

    /// <summary>A lower, further camera (50 m back, 16 m up): the same pitch is seen at a flatter angle, so depth is harder to measure.</summary>
    public static SyntheticCamera Low(ImageSide g1Side = ImageSide.Left) => new(52.5, 68 + 50, 16, 52.5, 34, 1500, g1Side);

    /// <summary>The picture point of a pitch point (pitch X from G1 to G2, Y from T1; domain-v1 section 3).</summary>
    public ImagePoint ToImage(PitchPoint p)
    {
        // Looking along -Y with Z up, picture right is -X and the near side is +Y. G1 left needs picture right = +X: lay the pitch with X mirrored (Xw = L - X, Yw = Y), T1 far.
        // G1 right is the half turn of that: Xw = X, Yw = W - Y, T1 near.
        var (xw, yw) = _g1Side == ImageSide.Left ? (PitchLength - p.X, p.Y) : (p.X, PitchWidth - p.Y);
        var x = (_m[0] * xw) + (_m[1] * yw) + _m[2];
        var y = (_m[3] * xw) + (_m[4] * yw) + _m[5];
        var w = (_m[6] * xw) + (_m[7] * yw) + _m[8];
        return new ImagePoint(x / w, y / w);
    }

    public PointCorrespondence Correspondence(PitchPoint p, Random? noise = null, double sigmaPx = 0)
    {
        var image = ToImage(p);
        var u = image.X;
        var v = image.Y;
        if (noise is not null && sigmaPx > 0)
        {
            u += Gauss(noise) * sigmaPx;
            v += Gauss(noise) * sigmaPx;
        }

        return new PointCorrespondence(u, v, p.X, p.Y);
    }

    public static double Gauss(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    private static double Dot(double[] a, double[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);

    private static double[] Cross(double[] a, double[] b) => [(a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0])];

    private static double[] Normalize(double[] a)
    {
        var n = Math.Sqrt(Dot(a, a));
        return [a[0] / n, a[1] / n, a[2] / n];
    }
}

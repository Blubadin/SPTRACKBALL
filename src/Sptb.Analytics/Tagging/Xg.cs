using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>What an expected-goals model may look at (F-36). Anything unknown stays UNKNOWN.</summary>
/// <param name="DistanceMetres">Distance to the middle of the attacked goal line.</param>
/// <param name="AngleRadians">Viewing angle between the posts.</param>
/// <param name="BodyPart">foot, head or other, when tagged.</param>
/// <param name="IsPenalty">The shot is a penalty (SPADL type shot_penalty).</param>
/// <param name="IsDirectFreeKick">The shot is a free-kick shot (SPADL type shot_freekick).</param>
public sealed record XgFeatures(Known<double> DistanceMetres, Known<double> AngleRadians, Known<string> BodyPart, bool IsPenalty, bool IsDirectFreeKick);

/// <summary>An expected-goals model. A model with coefficients is added by Claude once a licensed source is chosen; none exists yet.</summary>
public interface IXgModel
{
    /// <summary>Name of the model for reports.</summary>
    string Name { get; }

    /// <summary>Estimates the chance that the shot is a goal, or UNKNOWN.</summary>
    /// <param name="features">The shot features.</param>
    /// <returns>A probability in [0, 1] or UNKNOWN.</returns>
    Known<double> Estimate(XgFeatures features);
}

/// <summary>The placeholder model: every shot is <c>Unknown(NotApplicable)</c>. It holds no coefficients on purpose.</summary>
public sealed class NoXgModel : IXgModel
{
    /// <summary>The shared instance.</summary>
    public static NoXgModel Instance { get; } = new();

    /// <inheritdoc />
    public string Name => "none";

    /// <inheritdoc />
    public Known<double> Estimate(XgFeatures features) => Known.Unknown<double>(UnknownReason.NotApplicable);
}

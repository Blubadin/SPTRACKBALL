using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Sptb.Storage.Export;

namespace Sptb.Desktop.Export;

/// <summary>
/// The two derived values of the raw export that Storage cannot compute itself (Storage may not reference Analytics): the attack-normalised position and the SPADL category.
/// Both use the same functions as the Analyze page, so an exported number is the number the page shows.
/// </summary>
public static class ExportDerivationsFactory
{
    /// <summary>Gets the derivations of the application.</summary>
    public static ExportDerivations Create() => new()
    {
        AttackNormalize = AttackNormalizer.Normalize,
        SpadlCategory = SpadlCategoryOf,
    };

    private static Known<string> SpadlCategoryOf(Known<string> type, string code)
    {
        if (type.TryGetValue(out var t))
        {
            return SpadlTypeMap.TryGet(t, out var info) ? Known.Of(info.Category.ToString()) : Known.Unknown<string>(UnknownReason.NotApplicable);
        }

        return type.Reason == UnknownReason.Ambiguous && SpadlTypeMap.TryGetUnspecifiedSetPiece(code, out var unspecified)
            ? Known.Of(unspecified.Category.ToString())
            : Known.Unknown<string>(type.Reason!.Value);
    }
}

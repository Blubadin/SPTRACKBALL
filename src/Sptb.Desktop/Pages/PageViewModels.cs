using Sptb.Desktop.Localization;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;

namespace Sptb.Desktop.Pages;

/// <summary>A page that later tasks fill: its title and which tasks will fill it, in the current language.</summary>
public sealed class PlaceholderPageViewModel : LocalizedObject
{
    private readonly string _titleKey;
    private readonly string _bodyKey;

    /// <summary>Creates the placeholder.</summary>
    public PlaceholderPageViewModel(WorkspaceId id, string titleKey, string bodyKey)
    {
        Id = id;
        _titleKey = titleKey;
        _bodyKey = bodyKey;
    }

    /// <summary>Gets the workspace.</summary>
    public WorkspaceId Id { get; }

    /// <summary>Gets the page id for UI Automation.</summary>
    public string AutomationId => AutomationIds.Page(Id);

    /// <summary>Gets the page title.</summary>
    public string Title => Text[_titleKey];

    /// <summary>Gets the text that names the tasks that fill this page.</summary>
    public string Body => Text[_bodyKey];

    /// <summary>Gets the "not built yet" badge.</summary>
    public string Pending => Text[Resources.Strings.PagePending];
}

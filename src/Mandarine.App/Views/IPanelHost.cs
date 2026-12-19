using Mandarine.Core;
using Mandarine.Core.Actions;

namespace Mandarine.App.Views;

/// <summary>Services the application provides to its panels.</summary>
internal interface IPanelHost
{
    ActionCatalog Catalog { get; }

    ToolLocator Tools { get; }

    /// <summary>Show actions on a wheel rather than as a list.</summary>
    bool UseWheel { get; }

    /// <summary>Settings of the type of file being converted (images, PDF, others) on top of the general ones.</summary>
    ActionContext CreateContext(IReadOnlyList<string> files);

    /// <summary>Installs a missing tool; true when it can be used afterwards.</summary>
    Task<bool> InstallToolAsync(ExternalTool tool);

    void OpenSettings();

    /// <summary>Pinned actions (in order) and recently used ones (most recent first), by action id.</summary>
    IReadOnlyList<string> Favorites { get; }

    IReadOnlyList<string> RecentActions { get; }

    void ActionUsed(string id);

    void ToggleFavorite(string id);

    void MoveFavoriteFirst(string id);

    /// <summary>Windows notification; clicking it opens <paramref name="openPath"/> when given.</summary>
    void Notify(string title, string text, string? openPath = null, bool canUndo = false);
}

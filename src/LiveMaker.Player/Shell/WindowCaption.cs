namespace LiveMaker.Player;

/// <summary>The game title remains authoritative; a diagnostic suffix is only for the native window.</summary>
internal sealed class WindowCaption(string? gameTitle, Action<string> publish)
{
    public string GameTitle { get; private set; } = Normalize(gameTitle);
    public string? Summary { get; private set; }

    public void Set(string? gameTitle, string? summary)
    {
        string title = Normalize(gameTitle);
        if (title == GameTitle && summary == Summary) return;
        GameTitle = title; Summary = summary;
        publish(summary is null ? title : $"{title} | {summary}");
    }

    private static string Normalize(string? title) => string.IsNullOrWhiteSpace(title) ? "LiveMaker Player" : title;
}

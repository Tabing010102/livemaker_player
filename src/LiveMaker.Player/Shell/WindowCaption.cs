using System.Globalization;

namespace LiveMaker.Player;

/// <summary>The game title remains authoritative; a diagnostic suffix is only for the native window.</summary>
internal sealed class WindowCaption(string? gameTitle, Action<string> publish, Func<string?>? translatedTitle = null)
{
    public string GameTitle { get; private set; } = Effective(gameTitle, translatedTitle);
    public string? Summary { get; private set; }
    private float scale = 1;
    private double speed = 1;
    private string? sourceTitle = gameTitle;

    public void Refresh() => Set(sourceTitle, Summary, scale, speed);

    public void Set(string? gameTitle, string? summary, float viewportScale, double playbackSpeed)
    {
        sourceTitle = gameTitle;
        string title = Effective(gameTitle, translatedTitle);
        if (title == GameTitle && summary == Summary && scale == viewportScale && speed == playbackSpeed) return;
        GameTitle = title; Summary = summary; scale = viewportScale; speed = playbackSpeed;
        if (scale != 1) title += " | " + ScaleLabel(scale);
        if (speed != 1) title += string.Create(CultureInfo.InvariantCulture, $" | {speed}×");
        publish(summary is null ? title : $"{title} | {summary}");
    }

    internal static string ScaleLabel(float fit)
    {
        float percent = MathF.Round(fit * 100, 1, MidpointRounding.AwayFromZero);
        if (percent == 100 && fit != 1) return fit < 1 ? "<100%" : ">100%";
        return percent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    private static string Effective(string? source, Func<string?>? translation) => translation?.Invoke() is { } title && !string.IsNullOrWhiteSpace(title)
        ? title : string.IsNullOrWhiteSpace(source) ? "LiveMaker Player" : source;
}

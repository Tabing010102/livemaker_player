using System.Globalization;

namespace LiveMaker.Player;

/// <summary>The game title remains authoritative; a diagnostic suffix is only for the native window.</summary>
internal sealed class WindowCaption(string? gameTitle, Action<string> publish)
{
    public string GameTitle { get; private set; } = Normalize(gameTitle);
    public string? Summary { get; private set; }
    private float scale = 1;
    private double speed = 1;

    public void Set(string? gameTitle, string? summary, float viewportScale, double playbackSpeed)
    {
        string title = Normalize(gameTitle);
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

    private static string Normalize(string? title) => string.IsNullOrWhiteSpace(title) ? "LiveMaker Player" : title;
}

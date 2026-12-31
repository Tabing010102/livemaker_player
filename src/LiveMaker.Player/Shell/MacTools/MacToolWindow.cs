using System.Runtime.InteropServices;
using System.Text.Json;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed class MacToolWindow : IDisposable
{
    private const string Library = "LiveMakerTools";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly nint handle;
    private readonly List<(int Id, Task<object?> Reply)> pending = [];
    private bool ready;
    private long sessionGeneration;
    private string title = "";

    internal MacToolWindow(string tool, int width, int height, int minimumWidth = 480, int minimumHeight = 320)
    {
        static string Resource(string name)
        {
            using var stream = typeof(MacToolWindow).Assembly.GetManifestResourceStream("MacTools." + name)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        var html = Resource("window.html").Replace("/* STYLE */", Resource("window.css"), StringComparison.Ordinal)
            .Replace("/* SCRIPT */", Resource("window.js") + "\n" + Resource(tool + ".js"), StringComparison.Ordinal);
        handle = lm_tool_create(html, width, height, minimumWidth, minimumHeight);
    }

    internal bool Visible => lm_tool_visible(handle) != 0;
    internal void Show(string caption)
    {
        bool wasVisible = Visible;
        title = caption;
        lm_tool_show(handle, caption);
        if (ready && !wasVisible) Send("activate", true);
    }
    internal void Title(string caption)
    {
        if (title == caption) return;
        title = caption;
        lm_tool_title(handle, caption);
    }
    internal void Hide()
    {
        lm_tool_hide(handle);
        if (ready) Send("activate", false);
    }
    internal void Changed() { if (ready && Visible) Send("reloadTool", null); }
    internal void SetSession(long generation)
    {
        if (generation == sessionGeneration) return;
        sessionGeneration = generation;
        if (ready) Send("sessionChanged", generation);
    }

    internal void Poll(Func<string, JsonElement, Task<object?>> dispatch)
    {
        nint ptr;
        while ((ptr = lm_tool_take(handle)) != 0)
        {
            string message;
            try { message = Marshal.PtrToStringUTF8(ptr)!; } finally { lm_tool_free(ptr); }
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            int id = root.GetProperty("id").GetInt32();
            string action = root.GetProperty("action").GetString()!;
            if (action == "ready")
            {
                ready = true;
                if (sessionGeneration != 0) Send("sessionChanged", sessionGeneration);
                Send("activate", Visible); continue;
            }
            if (action != "labels" && root.TryGetProperty("generation", out var generation) && generation.GetInt64() != sessionGeneration)
            { Respond(id, null, null); continue; }
            if (action == "closed" && !Visible) Send("activate", false);
            try { pending.Add((id, dispatch(action, root.TryGetProperty("args", out var args) ? args.Clone() : default))); }
            catch (Exception ex) { Respond(id, null, ex.Message); }
        }
        for (int i = 0; i < pending.Count;)
        {
            var (id, task) = pending[i];
            if (!task.IsCompleted) { i++; continue; }
            object? result = null; string? error = null;
            try { result = task.GetAwaiter().GetResult(); } catch (Exception ex) { error = ex.Message; }
            // A handler may return a reply that the F3 queue completes on a later frame.
            if (result is Task<object?> queued) { pending[i] = (id, queued); continue; }
            pending.RemoveAt(i);
            try { Respond(id, result, error); }
            catch (Exception ex) { Respond(id, null, ex.Message); }
        }
    }

    internal static async Task<object?> Later<T>(Task<T> reply, Func<T, object?>? map = null)
    {
        var result = await reply.ConfigureAwait(false);
        return map is null ? result : map(result);
    }

    private void Respond(int id, object? result, string? error)
    {
        if (id != 0 || error != null) Send("reply", new { id, result, error });
    }
    private void Send(string function, object? value) =>
        lm_tool_send(handle, function + "(" + JsonSerializer.Serialize(value, Json) + ")");
    internal static Dictionary<string, string> Labels(ConsoleLocale ui) =>
        Enum.GetValues<UiText>().ToDictionary(k => k.ToString(), k => Caption(ui[k]));
    internal static string Caption(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\(&[A-Za-z]\)", "").Replace("&&", "\0", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal).Replace("\0", "&", StringComparison.Ordinal);

    public void Dispose() { pending.Clear(); lm_tool_destroy(handle); }

    [DllImport(Library)] private static extern nint lm_tool_create(string html, int width, int height, int minimumWidth, int minimumHeight);
    [DllImport(Library)] private static extern void lm_tool_show(nint handle, string title);
    [DllImport(Library)] private static extern void lm_tool_title(nint handle, string title);
    [DllImport(Library)] private static extern void lm_tool_hide(nint handle);
    [DllImport(Library)] private static extern int lm_tool_visible(nint handle);
    [DllImport(Library)] private static extern void lm_tool_send(nint handle, string script);
    [DllImport(Library)] private static extern nint lm_tool_take(nint handle);
    [DllImport(Library)] private static extern void lm_tool_free(nint pointer);
    [DllImport(Library)] internal static extern void lm_tool_copy(string text);
    [DllImport(Library)] private static extern void lm_tool_destroy(nint handle);
}

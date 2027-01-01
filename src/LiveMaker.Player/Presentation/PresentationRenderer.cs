using System.Numerics;
using System.Runtime.InteropServices;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;
using LiveMaker.Media.Diagnostics;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

/// <summary>Opaque scene targets at output resolution, with straight-alpha source textures.</summary>
public sealed partial class PresentationRenderer : IDisposable
{
    private readonly TextureCache textures;
    private readonly RaylibTextRenderer text;
    private readonly Shader shader;
    private readonly int brightnessLocation, opacityLocation, gainLocation, transformLocation, premultipliedLocation;
    private RenderTexture2D from, to, final;
    private PresentationList scene = new([]);
    // Travels with the corresponding final FBO, including when rendering the game without overlays.
    private sealed class FinalSceneCache
    {
        public PresentationList? RenderedScene; // null while invalid or displaying a blended frame
        public bool HasText, Updated;
        public readonly HashSet<RgbaImage> PixelImages = new(ReferenceEqualityComparer.Instance);
        public void Invalidate() { RenderedScene = null; HasText = false; PixelImages.Clear(); }
    }
    private FinalSceneCache finalScene = new();
    internal bool LastRenderUpdatedFinal => finalScene.Updated;
    internal long DrawnSceneCount { get; private set; }
    internal long PresentCount { get; private set; }
    internal bool CapturedThisFrame { get; private set; }
    private FlipEffect effect;
    private TransitionSettings transitionSettings = new(FlipEffect.None);
    private TimeSpan start, duration;
    private bool disposed;
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public Viewport Viewport { get; private set; }
    public int OutputWidth => final.Texture.Width;
    public int OutputHeight => final.Texture.Height;
    public CacheStatistics TextureStatistics => textures.Statistics;
    public CacheStatistics FontAtlasStatistics => text.Statistics;
    public CacheStatistics RenderTargetStatistics => new(3 + cinemaTargets.Count * 3 + waveTargets.Count + ScreenBlurTargets,
        (3L + cinemaTargets.Count * 3L + waveTargets.Count + ScreenBlurTargets) * OutputWidth * OutputHeight * 8, 0, 0, 0);
    public Action<MediaOperation>? Operation { get => textures.Operation; set => textures.Operation = value; }
    public long FontAtlasBudgetBytes { get => text.BudgetBytes; set => text.BudgetBytes = value; }
    public void BeginFrame()
    {
        if (text.BeginFrame()) InvalidateSharedResources();
    }
    public void EndFrame()
    {
        CapturedThisFrame = false;
        text.EndFrame();
        while (cinemaTargets.Count > preparedCinema.Count)
        {
            var pair = cinemaTargets[^1];
            Raylib.UnloadRenderTexture(pair.From); Raylib.UnloadRenderTexture(pair.To); Raylib.UnloadRenderTexture(pair.Result);
            cinemaTargets.RemoveAt(cinemaTargets.Count - 1);
        }
    }
    public long TextureBudgetBytes { get => textures.BudgetBytes; set => textures.BudgetBytes = value; }
    internal bool TexturesNeedTrim(bool recheckPins) => textures.NeedsTrim(recheckPins);
    internal void TrimIdleAtlases()
    {
        if (text.TrimIdle()) InvalidateSharedResources();
    }
    public void TrimTextures(HashSet<RgbaImage> retained)
    {
        SceneResources.Images(scene, retained);
        if (clean is not null) SceneResources.Images(clean.Scene, retained);
        retained.UnionWith(text.PixelImages);
        if (effect != FlipEffect.None && transitionSettings.Mask is { } mask) retained.Add(mask);
        if (clean is { Effect: not FlipEffect.None, Settings.Mask: { } gameMask }) retained.Add(gameMask);
        int before = textures.Count;
        textures.Trim(retained);
        if (textures.Count < before) InvalidateSharedResources();
    }
    private void InvalidateSharedResources()
    {
        finalScene.Invalidate();
        clean?.Cache.Invalidate();
    }

    public PresentationRenderer(int logicalWidth, int logicalHeight, int outputWidth, int outputHeight, FontProvider fonts, CacheLifetime? lifetime = null)
    {
        LogicalWidth = logicalWidth; LogicalHeight = logicalHeight;
        lifetime ??= new(); textures = new(lifetime: lifetime); text = new(fonts, textures, lifetime);
        shader = Raylib.LoadShaderFromMemory("""
            #version 330
            in vec3 vertexPosition;
            in vec2 vertexTexCoord;
            in vec4 vertexColor;
            uniform mat4 mvp;
            uniform mat4 itemTransform;
            out vec2 fragTexCoord;
            out vec4 fragColor;
            void main() {
                fragTexCoord = vertexTexCoord;
                fragColor = vertexColor;
                gl_Position = mvp * itemTransform * vec4(vertexPosition, 1.0);
            }
            """, """
            #version 330
            in vec2 fragTexCoord;
            in vec4 fragColor;
            uniform sampler2D texture0;
            uniform float brightness;
            uniform float opacity;
            uniform float gain;
            uniform int premultiplied;
            out vec4 finalColor;
            void main() {
                vec4 c = texture(texture0, fragTexCoord) * fragColor;
                finalColor = vec4(clamp(c.rgb * brightness, 0.0, 1.0) * gain * (premultiplied != 0 ? opacity : 1.0), c.a * opacity);
            }
            """);
        if (!Raylib.IsShaderValid(shader)) throw new InvalidOperationException("Brightness shader failed.");
        brightnessLocation = Raylib.GetShaderLocation(shader, "brightness");
        opacityLocation = Raylib.GetShaderLocation(shader, "opacity");
        gainLocation = Raylib.GetShaderLocation(shader, "gain");
        premultipliedLocation = Raylib.GetShaderLocation(shader, "premultiplied");
        transformLocation = Raylib.GetShaderLocation(shader, "itemTransform");
        InitializeTransitions();
        Resize(outputWidth, outputHeight);
    }

    public void Resize(int width, int height)
    {
        var viewport = Viewport.Fit(LogicalWidth, LogicalHeight, width, height);
        if (width == OutputWidth && height == OutputHeight && viewport == Viewport) return;
        Viewport = viewport;
        finalScene.Invalidate();
        ReleaseGameLayer(); ReleaseTargets();
        from = Raylib.LoadRenderTexture(width, height); to = Raylib.LoadRenderTexture(width, height); final = Raylib.LoadRenderTexture(width, height);
        if (!Raylib.IsRenderTextureValid(from) || !Raylib.IsRenderTextureValid(to) || !Raylib.IsRenderTextureValid(final)) throw new InvalidOperationException("Could not allocate render targets.");
        foreach (var target in new[] { from, to, final }) { Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Black); Raylib.EndTextureMode(); }
        effect = FlipEffect.None;
    }

    public void SetScene(PresentationList value) => scene = value;

    public void TransitionTo(PresentationList value, FlipEffect transition, TimeSpan transitionDuration, TimeSpan now)
        => TransitionTo(value, new TransitionSettings(transition), transitionDuration, now);

    public void TransitionTo(PresentationList value, TransitionSettings transition, TimeSpan transitionDuration, TimeSpan now, PresentationList? outgoing = null)
    {
        if (transitionDuration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(transitionDuration));
        finalScene.Invalidate();
        if (outgoing is not null && (effect == FlipEffect.None || now >= start + duration)) DrawSceneTo(from, outgoing);
        else { Raylib.BeginTextureMode(from); Raylib.ClearBackground(Color.Black); DrawTarget(final, 1); Raylib.EndTextureMode(); }
        ReleaseScreenBlur();
        scene = value; effect = transitionDuration == TimeSpan.Zero ? FlipEffect.None : transition.Effect; transitionSettings = transition;
        start = now; duration = transitionDuration;
        if (effect is FlipEffect.BlurWhite or FlipEffect.BlurBlack) FreezeScreenBlur(value);
    }

    public void Render(TimeSpan now, bool drawToWindow = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        finalScene.Updated = effect != FlipEffect.None || finalScene.RenderedScene is not { } previous || !SceneVisuals.Equal(scene, previous);
        if (!finalScene.Updated)
        {
            if (finalScene.HasText) text.TouchUsed(finalScene.PixelImages);
        }
        else RenderFinal(now);
        if (drawToWindow) Present();
    }

    private void RenderFinal(TimeSpan now)
    {
        float progress = effect == FlipEffect.None ? 1 : Math.Clamp((float)((now - start).TotalSeconds / duration.TotalSeconds), 0, 1);
        bool blur = effect is FlipEffect.BlurWhite or FlipEffect.BlurBlack;
        finalScene.Invalidate();
        if (progress >= 1)
        {
            // The transition shader returns nextImage unchanged at this endpoint.
            text.TargetPixelImages = finalScene.PixelImages;
            try { DrawSceneTo(final, scene); }
            finally { text.TargetPixelImages = null; }
            effect = FlipEffect.None;
            if (blur) ReleaseScreenBlur();
            finalScene.RenderedScene = SceneVisuals.Snapshot(scene, ref finalScene.HasText);
            return;
        }
        DrawSceneTo(to, scene);
        int phase = -1;
        if (blur || effect is FlipEffect.White or FlipEffect.Black)
            phase = (int)((Int128)Math.Max(0, (now - start).Ticks) * (blur ? 639 : 511) / duration.Ticks);
        Raylib.BeginTextureMode(final); Raylib.ClearBackground(Color.Black);
        ComposeTransition(from, to, new(0, 0, LogicalWidth, LogicalHeight), transitionSettings with { Effect = effect }, progress, (float)duration.TotalMilliseconds,
            phase, blur && phase >= 0 ? (phase < 320 ? blurredFrom.Texture : blurredTo.Texture) : default);
        Raylib.EndTextureMode();
    }

    internal void Present()
    {
        Raylib.BeginDrawing(); Raylib.ClearBackground(Color.Black);
        var source = new Rectangle(0, 0, OutputWidth, -OutputHeight); var dest = new Rectangle(0, 0, Raylib.GetScreenWidth(), Raylib.GetScreenHeight());
        int currentWidth = Raylib.GetRenderWidth(), currentHeight = Raylib.GetRenderHeight();
        if (currentWidth > 0 && currentHeight > 0 && (OutputWidth != currentWidth || OutputHeight != currentHeight))
        {
            var fit = Viewport.Fit(LogicalWidth, LogicalHeight, currentWidth, currentHeight);
            source = new(Viewport.X, OutputHeight - Viewport.Y - Viewport.Height, Viewport.Width, -Viewport.Height);
            dest = new(fit.X * dest.Width / currentWidth, fit.Y * dest.Height / currentHeight, fit.Width * dest.Width / currentWidth, fit.Height * dest.Height / currentHeight);
        }
        Raylib.DrawTexturePro(final.Texture, source, dest, Vector2.Zero, 0, Color.White);
        Shell.GameScreenshots.EndDrawing();
        PresentCount++;
    }

    private void DrawItem(PresentationItem item)
    {
        long alpha = Math.Max(item.Alpha, 0);
        float opacity = (alpha > 255 ? alpha - 256 : alpha) / 255f;
        if (opacity == 0) return;
        RectF clip = Intersect(item.Clip ?? new(0, 0, LogicalWidth, LogicalHeight), new(0, 0, LogicalWidth, LogicalHeight));
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var c = OutputRect(clip);
        Raylib.BeginScissorMode((int)MathF.Ceiling(c.X), (int)MathF.Ceiling(c.Y), Math.Max(0, (int)MathF.Floor(c.X + c.Width) - (int)MathF.Ceiling(c.X)), Math.Max(0, (int)MathF.Floor(c.Y + c.Height) - (int)MathF.Ceiling(c.Y)));
        Raylib.SetShaderValue(shader, brightnessLocation, Math.Clamp(item.Brightness, 0, 1), ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, opacityLocation, alpha > 255 ? 1f : opacity, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, gainLocation, alpha > 255 ? opacity : 1f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, premultipliedLocation, item is CinemaTransitionItem ? 1 : 0, ShaderUniformDataType.Int);
        var t = Matrix3x2.CreateTranslation(-Viewport.X, -Viewport.Y) * Matrix3x2.CreateScale(1 / Viewport.Scale)
            * item.Transform * Matrix3x2.CreateScale(Viewport.Scale) * Matrix3x2.CreateTranslation(Viewport.X, Viewport.Y);
        Raylib.SetShaderValueMatrix(shader, transformLocation, Matrix4x4.Transpose(new Matrix4x4(t.M11, t.M12, 0, 0, t.M21, t.M22, 0, 0, 0, 0, 1, 0, t.M31, t.M32, 0, 1)));
        Raylib.BeginShaderMode(shader);
        Blend(alpha > 255);
        switch (item)
        {
            case SolidItem solid: Raylib.DrawRectangleRec(OutputRect(solid.Destination), ColorOf(solid.Color)); break;
            case TileRunItem run: DrawTiles(run); break;
            case SpriteItem sprite:
                var source = sprite.Source ?? new(0, 0, sprite.Image.Width, sprite.Image.Height);
                var destination = sprite.Destination with { X = sprite.Destination.X + sprite.RotationOrigin.X, Y = sprite.Destination.Y + sprite.RotationOrigin.Y };
                Raylib.DrawTexturePro(sprite.TextureRevision is { } revision ? textures.Get(sprite.Image, revision) : textures.Get(sprite.Image), new(source.X, source.Y, source.Width, source.Height), OutputRect(destination), sprite.RotationOrigin * Viewport.Scale, sprite.Rotation * 180 / MathF.PI, Color.White); break;
            case ParticleBatchItem particles:
                foreach (var particle in particles.Sprites)
                    Raylib.DrawTexturePro(textures.Get(particle.Image), new(0, 0, particle.Image.Width, particle.Image.Height), OutputRect(particle.Destination),
                        new Vector2(particle.Destination.Width, particle.Destination.Height) * Viewport.Scale / 2, particle.Rotation * 180 / MathF.PI, Color.White);
                break;
            case WaveItem wave: DrawWave(wave); break;
            case TextItem words: text.Draw(words, Viewport); break;
            case CinemaTransitionItem cinema: DrawCinemaTransition(cinema); break;
        }
        Raylib.EndBlendMode(); Raylib.EndShaderMode(); Raylib.EndScissorMode();
    }

    private void DrawTiles(TileRunItem run)
    {
        var first = run.First;
        if (!(run.Step.X > 0 && run.Step.Y > 0 && first.X < run.End.X && first.Y < run.End.Y)) return;
        var texture = textures.Get(run.Image);
        var source = new Rectangle(0, 0, run.Image.Width, run.Image.Height);
        // Keep the original per-quad filtering, floating-point increments, overlap order and cap.
        int count = 0;
        for (float y = first.Y; y < run.End.Y && count < 100_000; y += run.Step.Y)
            for (float x = first.X; x < run.End.X && count < 100_000; x += run.Step.X, count++)
                Raylib.DrawTexturePro(texture, source, OutputRect(first with { X = x, Y = y }), Vector2.Zero, 0, Color.White);
    }

    private void DrawTarget(RenderTexture2D target, float opacity)
    {
        Blend(false);
        Raylib.DrawTextureRec(target.Texture, new(0, 0, OutputWidth, -OutputHeight), Vector2.Zero, new Color(255, 255, 255, (int)MathF.Round(opacity * 255)));
        Raylib.EndBlendMode();
    }

    private static void Blend(bool additive)
    {
        // RGB: source-over or additive. Alpha: preserve opaque target, avoiding second-pass darkening.
        Rlgl.SetBlendFactorsSeparate(0x0302, additive ? 1 : 0x0303, additive ? 0 : 1, additive ? 1 : 0x0303, 0x8006, 0x8006);
        Raylib.BeginBlendMode(BlendMode.CustomSeparate);
    }

    public RgbaImage Capture()
    {
        CapturedThisFrame = true;
        return CaptureTarget(final);
    }

    public RgbaImage CaptureScene(PresentationList value)
    {
        CapturedThisFrame = true;
        var target = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
        try { DrawSceneTo(target, value); return CaptureTarget(target); }
        finally { Raylib.UnloadRenderTexture(target); }
    }
    private void DrawSceneTo(RenderTexture2D target, PresentationList value)
    {
        DrawnSceneCount++;
        PrepareCinemaTransitions(value);
        Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Black);
        Raylib.DrawRectangleRec(new(Viewport.X, Viewport.Y, Viewport.Width, Viewport.Height), ColorOf(value.Background) with { A = 255 });
        foreach (var item in value.Items) DrawItem(item);
        Raylib.EndTextureMode();
    }
    private static unsafe RgbaImage CaptureTarget(RenderTexture2D target)
    {
        var image = Raylib.LoadImageFromTexture(target.Texture);
        try
        {
            Raylib.ImageFlipVertical(ref image);
            Raylib.ImageFormat(ref image, PixelFormat.UncompressedR8G8B8A8);
            var bytes = new byte[checked(image.Width * image.Height * 4)];
            Marshal.Copy((nint)image.Data, bytes, 0, bytes.Length);
            return new(image.Width, image.Height, bytes);
        }
        finally { Raylib.UnloadImage(image); }
    }
    public void SavePng(string path) { using var stream = File.Create(path); StandardImageCodec.WritePng(Capture(), stream); }
    public void Invalidate(RgbaImage image)
    {
        InvalidateSharedResources();
        textures.Invalidate(image);
    }
    private Rectangle OutputRect(RectF r) => new(Viewport.X + r.X * Viewport.Scale, Viewport.Y + r.Y * Viewport.Scale, r.Width * Viewport.Scale, r.Height * Viewport.Scale);
    private static Color ColorOf(TextColor c) => new(c.R, c.G, c.B, c.A);
    private static RectF Intersect(RectF a, RectF b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X), Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
    private void ReleaseTargets()
    {
        ReleaseScreenBlur();
        if (from.Id != 0) Raylib.UnloadRenderTexture(from);
        if (to.Id != 0) Raylib.UnloadRenderTexture(to);
        if (final.Id != 0) Raylib.UnloadRenderTexture(final);
        from = to = final = default;
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; text.Dispose(); textures.Dispose(); ReleaseGameLayer(); ReleaseTargets(); ReleaseCinemaTransitions(); ReleaseWaves(); Raylib.UnloadShader(shader); Raylib.UnloadShader(transitionShader);
        if (screenBlurShader.Id != 0) Raylib.UnloadShader(screenBlurShader);
    }
}

using System.Numerics;
using System.Runtime.InteropServices;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

/// <summary>Opaque scene targets at output resolution, with straight-alpha source textures.</summary>
public sealed partial class PresentationRenderer : IDisposable
{
    private readonly TextureCache textures = new();
    private readonly RaylibTextRenderer text;
    private readonly Shader shader;
    private readonly int brightnessLocation, opacityLocation, brightnessOffsetLocation, gainLocation, transformLocation;
    private RenderTexture2D from, to, final;
    private PresentationList scene = new([]);
    private FlipEffect effect;
    private TimeSpan start, duration;
    private bool disposed;
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public Viewport Viewport { get; private set; }
    public int OutputWidth => final.Texture.Width;
    public int OutputHeight => final.Texture.Height;

    public PresentationRenderer(int logicalWidth, int logicalHeight, int outputWidth, int outputHeight, FontProvider fonts)
    {
        LogicalWidth = logicalWidth; LogicalHeight = logicalHeight;
        text = new(fonts, textures);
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
            uniform float brightnessOffset;
            uniform float opacity;
            uniform float gain;
            out vec4 finalColor;
            void main() {
                vec4 c = texture(texture0, fragTexCoord) * fragColor;
                finalColor = vec4(clamp(c.rgb * brightness + brightnessOffset, 0.0, 1.0) * gain, c.a * opacity);
            }
            """);
        if (!Raylib.IsShaderValid(shader)) throw new InvalidOperationException("Brightness shader failed.");
        brightnessLocation = Raylib.GetShaderLocation(shader, "brightness");
        opacityLocation = Raylib.GetShaderLocation(shader, "opacity");
        brightnessOffsetLocation = Raylib.GetShaderLocation(shader, "brightnessOffset");
        gainLocation = Raylib.GetShaderLocation(shader, "gain");
        transformLocation = Raylib.GetShaderLocation(shader, "itemTransform");
        Resize(outputWidth, outputHeight);
    }

    public void Resize(int width, int height)
    {
        Viewport = Viewport.Fit(LogicalWidth, LogicalHeight, width, height);
        if (width == OutputWidth && height == OutputHeight) return;
        ReleaseTargets();
        from = Raylib.LoadRenderTexture(width, height); to = Raylib.LoadRenderTexture(width, height); final = Raylib.LoadRenderTexture(width, height);
        if (!Raylib.IsRenderTextureValid(from) || !Raylib.IsRenderTextureValid(to) || !Raylib.IsRenderTextureValid(final)) throw new InvalidOperationException("Could not allocate render targets.");
        foreach (var target in new[] { from, to, final }) { Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Black); Raylib.EndTextureMode(); }
        effect = FlipEffect.None;
    }

    public void SetScene(PresentationList value) => scene = value;

    public void TransitionTo(PresentationList value, FlipEffect transition, TimeSpan transitionDuration, TimeSpan now)
    {
        if (transitionDuration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(transitionDuration));
        Raylib.BeginTextureMode(from); Raylib.ClearBackground(Color.Black); DrawTarget(final, 1); Raylib.EndTextureMode();
        scene = value; effect = transitionDuration == TimeSpan.Zero ? FlipEffect.None : transition;
        start = now; duration = transitionDuration;
    }

    public void Render(TimeSpan now, bool drawToWindow = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        PrepareCinemaTransitions(scene);
        Raylib.BeginTextureMode(to);
        Raylib.ClearBackground(Color.Black);
        // Letterbox bars always remain opaque black.
        Raylib.DrawRectangleRec(new(Viewport.X, Viewport.Y, Viewport.Width, Viewport.Height), ColorOf(scene.Background) with { A = 255 });
        foreach (var item in scene.Items) DrawItem(item);
        Raylib.EndTextureMode();
        float progress = effect == FlipEffect.None ? 1 : Math.Clamp((float)((now - start).TotalSeconds / duration.TotalSeconds), 0, 1);
        Raylib.BeginTextureMode(final); Raylib.ClearBackground(Color.Black);
        switch (effect)
        {
            case FlipEffect.Fade: DrawTarget(from, 1); DrawTarget(to, progress); break;
            case FlipEffect.White:
            case FlipEffect.Black:
                DrawTarget(progress < .5f ? from : to, 1);
                Overlay(effect == FlipEffect.White ? Color.White : Color.Black, 1 - Math.Abs(progress * 2 - 1)); break;
            case FlipEffect.Flash: DrawTarget(to, 1); Overlay(Color.White, 1 - progress); break;
            default: DrawTarget(to, 1); break;
        }
        Raylib.EndTextureMode();
        if (progress >= 1) effect = FlipEffect.None;
        if (drawToWindow)
        {
            Raylib.BeginDrawing(); Raylib.ClearBackground(Color.Black);
            Raylib.DrawTexturePro(final.Texture, new(0, 0, OutputWidth, -OutputHeight), new(0, 0, Raylib.GetScreenWidth(), Raylib.GetScreenHeight()), Vector2.Zero, 0, Color.White);
            Raylib.EndDrawing();
        }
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
        Raylib.SetShaderValue(shader, brightnessLocation, Math.Max(0, item.Brightness), ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, brightnessOffsetLocation, item.BrightnessOffset, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, opacityLocation, alpha > 255 ? 1f : opacity, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(shader, gainLocation, alpha > 255 ? opacity : 1f, ShaderUniformDataType.Float);
        var t = Matrix3x2.CreateTranslation(-Viewport.X, -Viewport.Y) * Matrix3x2.CreateScale(1 / Viewport.Scale)
            * item.Transform * Matrix3x2.CreateScale(Viewport.Scale) * Matrix3x2.CreateTranslation(Viewport.X, Viewport.Y);
        Raylib.SetShaderValueMatrix(shader, transformLocation, Matrix4x4.Transpose(new Matrix4x4(t.M11, t.M12, 0, 0, t.M21, t.M22, 0, 0, 0, 0, 1, 0, t.M31, t.M32, 0, 1)));
        Raylib.BeginShaderMode(shader);
        Blend(alpha > 255);
        switch (item)
        {
            case SolidItem solid: Raylib.DrawRectangleRec(OutputRect(solid.Destination), ColorOf(solid.Color)); break;
            case SpriteItem sprite:
                var source = sprite.Source ?? new(0, 0, sprite.Image.Width, sprite.Image.Height);
                var destination = sprite.Destination with { X = sprite.Destination.X + sprite.RotationOrigin.X, Y = sprite.Destination.Y + sprite.RotationOrigin.Y };
                Raylib.DrawTexturePro(textures.Get(sprite.Image), new(source.X, source.Y, source.Width, source.Height), OutputRect(destination), sprite.RotationOrigin * Viewport.Scale, sprite.Rotation * 180 / MathF.PI, Color.White); break;
            case TextItem words: text.Draw(words, Viewport); break;
            case CinemaTransitionItem cinema: DrawCinemaTransition(cinema); break;
        }
        Raylib.EndBlendMode(); Raylib.EndShaderMode(); Raylib.EndScissorMode();
    }

    private void Overlay(Color color, float opacity)
    {
        Blend(false);
        color.A = (byte)MathF.Round(opacity * 255);
        Raylib.DrawRectangleRec(new(Viewport.X, Viewport.Y, Viewport.Width, Viewport.Height), color);
        Raylib.EndBlendMode();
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

    public unsafe RgbaImage Capture()
        => CaptureTarget(final);

    public RgbaImage CaptureScene(PresentationList value)
    {
        PrepareCinemaTransitions(value);
        var target = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
        try
        {
            Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Black);
            Raylib.DrawRectangleRec(new(Viewport.X, Viewport.Y, Viewport.Width, Viewport.Height), ColorOf(value.Background) with { A = 255 });
            foreach (var item in value.Items) DrawItem(item);
            Raylib.EndTextureMode();
            return CaptureTarget(target);
        }
        finally { Raylib.UnloadRenderTexture(target); }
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
    public void Invalidate(RgbaImage image) => textures.Invalidate(image);
    private Rectangle OutputRect(RectF r) => new(Viewport.X + r.X * Viewport.Scale, Viewport.Y + r.Y * Viewport.Scale, r.Width * Viewport.Scale, r.Height * Viewport.Scale);
    private static Color ColorOf(TextColor c) => new(c.R, c.G, c.B, c.A);
    private static RectF Intersect(RectF a, RectF b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X), Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
    private void ReleaseTargets()
    {
        if (from.Id != 0) Raylib.UnloadRenderTexture(from);
        if (to.Id != 0) Raylib.UnloadRenderTexture(to);
        if (final.Id != 0) Raylib.UnloadRenderTexture(final);
        from = to = final = default;
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; text.Dispose(); textures.Dispose(); ReleaseTargets(); ReleaseCinemaTransitions(); Raylib.UnloadShader(shader);
    }
}

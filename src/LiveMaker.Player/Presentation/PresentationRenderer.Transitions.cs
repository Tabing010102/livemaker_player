using System.Numerics;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

public sealed partial class PresentationRenderer
{
    private Shader transitionShader;
    private readonly Dictionary<string, int> transitionUniforms = new(StringComparer.Ordinal);

    private void InitializeTransitions()
    {
        transitionShader = Raylib.LoadShaderFromMemory(null, TransitionShader.Fragment);
        if (!Raylib.IsShaderValid(transitionShader)) throw new InvalidOperationException("Transition shader failed.");
        foreach (string name in new[] { "nextImage", "maskImage", "blurredImage", "screenPhase", "outputSize", "area", "logicalSize", "maskSize", "effect", "progress", "durationMs", "parameters", "reverse", "differenceOnly", "hasMask" })
            transitionUniforms[name] = Raylib.GetShaderLocation(transitionShader, name);
    }

    private void ComposeTransition(RenderTexture2D previous, RenderTexture2D next, RectF bounds, TransitionSettings settings, float progress, float durationMs,
        int screenPhase = -1, Texture2D blurred = default)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var rect = OutputRect(bounds);
        Raylib.BeginShaderMode(transitionShader);
        Raylib.SetShaderValue(transitionShader, transitionUniforms["outputSize"], new Vector2(OutputWidth, OutputHeight), ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(transitionShader, transitionUniforms["area"], new Vector4(rect.X, rect.Y, rect.Width, rect.Height), ShaderUniformDataType.Vec4);
        Raylib.SetShaderValue(transitionShader, transitionUniforms["logicalSize"], new Vector2(bounds.Width, bounds.Height), ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(transitionShader, transitionUniforms["maskSize"], new Vector2(settings.Mask?.Width ?? 1, settings.Mask?.Height ?? 1), ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(transitionShader, transitionUniforms["parameters"], new Vector2(settings.Parameter0, settings.Parameter1), ShaderUniformDataType.Vec2);
        Float("progress", Math.Clamp(progress, 0, 1)); Float("durationMs", Math.Max(1, durationMs));
        Int("effect", (int)settings.Effect); Int("reverse", settings.Reverse ? 1 : 0); Int("differenceOnly", settings.DifferenceOnly ? 1 : 0); Int("hasMask", settings.Mask is null ? 0 : 1);
        Int("screenPhase", screenPhase);
        // Both opaque screen targets and transparent Cinema layers contain premultiplied RGB.
        Rlgl.SetBlendFactorsSeparate(1, 0, 1, 0, 0x8006, 0x8006); Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        // Uniform writes flush raylib's batch and its auxiliary sampler bindings. Bind textures last.
        Raylib.SetShaderValueTexture(transitionShader, transitionUniforms["nextImage"], next.Texture);
        if (blurred.Id != 0) Raylib.SetShaderValueTexture(transitionShader, transitionUniforms["blurredImage"], blurred);
        if (settings.Mask is { } mask) Raylib.SetShaderValueTexture(transitionShader, transitionUniforms["maskImage"], textures.Get(mask));
        Raylib.DrawTextureRec(previous.Texture, new(0, 0, OutputWidth, -OutputHeight), Vector2.Zero, Color.White);
        Raylib.EndBlendMode(); Raylib.EndShaderMode();

        void Float(string name, float value) => Raylib.SetShaderValue(transitionShader, transitionUniforms[name], value, ShaderUniformDataType.Float);
        void Int(string name, int value) => Raylib.SetShaderValue(transitionShader, transitionUniforms[name], value, ShaderUniformDataType.Int);
    }
}

using System.Numerics;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

public sealed partial class PresentationRenderer
{
    private RenderTexture2D blurredFrom, blurredTo;
    private Shader screenBlurShader;
    private int blurArea, blurAxis, blurRadius;
    private int ScreenBlurTargets => blurredFrom.Id == 0 ? 0 : 2;

    // TWipeBlurWhite/Black take both box-filtered copies when the wipe starts. Only the
    // sharp destination follows later scene changes. 'to' is scratch here (redrawn each
    // Render); keep 'final' intact in case a second Flip interrupts before a frame is shown.
    private void FreezeScreenBlur(PresentationList incoming)
    {
        if (screenBlurShader.Id == 0)
        {
            screenBlurShader = Raylib.LoadShaderFromMemory(null, """
                #version 330
                uniform sampler2D texture0;
                uniform vec4 content;
                uniform int vertical, radius;
                out vec4 finalColor;
                void main() {
                    ivec2 p = ivec2(gl_FragCoord.xy);
                    ivec2 lo = ivec2(ceil(content.xy - 0.5));
                    ivec2 hi = ivec2(ceil(content.xy + content.zw - 0.5)) - 1;
                    if (any(lessThan(p, lo)) || any(greaterThan(p, hi))) { finalColor = vec4(0,0,0,1); return; }
                    ivec2 axis = vertical != 0 ? ivec2(0,1) : ivec2(1,0);
                    int first = max(-radius, (lo-p)[vertical]);
                    int last = min(radius, (hi-p)[vertical]);
                    vec3 sum = vec3(0);
                    for (int i = first; i <= last; ++i) sum += texelFetch(texture0, p + axis*i, 0).rgb;
                    finalColor = vec4(sum / float(last-first+1), 1);
                }
                """);
            if (!Raylib.IsShaderValid(screenBlurShader)) throw new InvalidOperationException("Screen blur shader failed.");
            blurArea = Raylib.GetShaderLocation(screenBlurShader, "content");
            blurAxis = Raylib.GetShaderLocation(screenBlurShader, "vertical");
            blurRadius = Raylib.GetShaderLocation(screenBlurShader, "radius");
        }
        blurredFrom = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
        blurredTo = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
        if (!Raylib.IsRenderTextureValid(blurredFrom) || !Raylib.IsRenderTextureValid(blurredTo)) throw new InvalidOperationException("Could not allocate screen blur targets.");
        Raylib.SetShaderValue(screenBlurShader, blurArea, new Vector4(Viewport.X, OutputHeight - Viewport.Y - Viewport.Height, Viewport.Width, Viewport.Height), ShaderUniformDataType.Vec4);
        int radius = (int)MathF.Round((Math.Min(LogicalWidth, LogicalHeight) / 20) * Viewport.Scale);
        Raylib.SetShaderValue(screenBlurShader, blurRadius, radius, ShaderUniformDataType.Int);
        Filter(from, to, 0); Filter(to, blurredFrom, 1);
        DrawSceneTo(blurredTo, incoming);
        Filter(blurredTo, to, 0); Filter(to, blurredTo, 1);

        void Filter(RenderTexture2D source, RenderTexture2D target, int vertical)
        {
            Raylib.BeginTextureMode(target); Raylib.BeginShaderMode(screenBlurShader);
            Raylib.SetShaderValue(screenBlurShader, blurAxis, vertical, ShaderUniformDataType.Int);
            Raylib.DrawTextureRec(source.Texture, new(0, 0, OutputWidth, -OutputHeight), Vector2.Zero, Color.White);
            Raylib.EndShaderMode(); Raylib.EndTextureMode();
        }
    }

    private void ReleaseScreenBlur()
    {
        if (blurredFrom.Id != 0) Raylib.UnloadRenderTexture(blurredFrom);
        if (blurredTo.Id != 0) Raylib.UnloadRenderTexture(blurredTo);
        blurredFrom = blurredTo = default;
    }
}

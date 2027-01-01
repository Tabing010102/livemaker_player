using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private readonly Dictionary<string, (GameFileVersion Version, (int Width, int Height, int Count) Size)> imageSizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> mediaStops = new(StringComparer.OrdinalIgnoreCase);
    private SceneObject? autoSelectedMenu;
    private string autoSelectedText = "";
    private string autoSelectedSource = "";
    private SceneObject? autoPressedButton;
    private void CreateObject(LsbCommand command, SceneObjectKind kind)
    {
        var nameExpression = command.Components.FirstOrDefault(c => c.Property == PropertyType.PR_NAME)?.Expression;
        var name = nameExpression is null || nameExpression.Operations.Count == 0 ? "" : Expressions.Evaluator.Evaluate(nameExpression).AsString();
        if (name.Length == 0) { ReportUnimplemented("object", "unnamed:" + kind); return; }
        var item = Scene.Create(name, kind);
        item.Origin = Location;
        InitializeVisual(item);
        foreach (var parameter in command.Components)
        {
            if (parameter.Property == PropertyType.PR_NAME || parameter.Expression.Operations.Count == 0) continue;
            if (kind == SceneObjectKind.Image && parameter.Property == PropertyType.PR_DELAY)
            {
                SetProperty(name, parameter.Property, Expressions.Evaluator.Evaluate(parameter.Expression));
                item.ImageDelayExpression = parameter.Expression;
                if (item.ImageAnimation is { } imageAnimation) imageAnimation.DelayExpression = parameter.Expression;
                continue;
            }
            if (kind == SceneObjectKind.Particle && IsEmissionExpression(parameter.Property))
            { item.Visual!.Expressions[parameter.Property] = parameter.Expression; continue; }
            SetProperty(name, parameter.Property, Expressions.Evaluator.Evaluate(parameter.Expression));
        }
        if (item.Cinema is not null) UpdateCinema(item);
        UpdateVisual(item);
        if (kind == SceneObjectKind.Button) UpdateControl(item);
        if (kind == SceneObjectKind.Timer) item.NextTimerTick = Now + Math.Max(0, item.Get(PropertyType.PR_DELAY).AsInt());
        if (kind is SceneObjectKind.Sound or SceneObjectKind.Movie)
        {
            var host = MediaHost(item);
            ApplyMediaVolume(item);
            host.Play(name, item.Get(PropertyType.PR_REPEAT).AsBool(), Now, Math.Max(0, item.Get(PropertyType.PR_DELAY).AsFloat()));
            host.SetPaused(name, item.Get(PropertyType.PR_PAUSED).AsBool() || kind == SceneObjectKind.Movie && item.Get(PropertyType.PR_ANIPAUSED).AsBool(), Now);
            var playback = host.GetPlayback(name);
            item.MediaWasPlaying = playback.Playing || kind == SceneObjectKind.Movie && playback.Paused;
        }
        if (kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu)
        {
            systemValues["@SelIndex"] = -1; systemValues["@SelStr"] = "";
            item.Control.Phase = MenuPhase.Opening;
            item.Control.PhaseUntil = Now + Math.Max(0, item.Get(PropertyType.PR_DELAY).AsInt());
            QueueObjectEvent(item, PropertyType.PR_ONOPENING);
        }
    }
    public LmValue GetProperty(string name, PropertyType property)
    {
        if (!Enum.IsDefined(property)) { ReportUnimplemented("prop", ((int)property).ToString(System.Globalization.CultureInfo.InvariantCulture)); return 0; }
        var item = Scene.Find(name);
        if (item is null) return PreviewChildProperty(name, property);
        if (item.Visual is { } visual && item.Kind is SceneObjectKind.Particle or SceneObjectKind.Fire or SceneObjectKind.Wave)
        {
            if (property == PropertyType.PR_PLAYING) return !CinemaPaused(item);
            if (item.Kind == SceneObjectKind.Fire && property is PropertyType.PR_WIDTH or PropertyType.PR_HEIGHT)
                return (int)Math.Round(item.Get(property == PropertyType.PR_WIDTH ? PropertyType.PR_ORIGWIDTH : PropertyType.PR_ORIGHEIGHT).AsInt()
                    * item.Get(property == PropertyType.PR_WIDTH ? PropertyType.PR_FLOATZOOMX : PropertyType.PR_FLOATZOOMY).AsFloat());
        }
        if (item.PropertyMotion is { } motion)
        {
            if (property == PropertyType.PR_PLAYING) return !item.Get(PropertyType.PR_PAUSED).AsBool();
            if (property == PropertyType.PR_NAME && motion.Anonymous) return "";
        }
        if (item.Kind == SceneObjectKind.Button && property == PropertyType.PR_PLAYING)
            return !item.Control.Animation.Finished && ControlVisual.ButtonSource(item).Length > 0 && !CinemaPaused(item);
        if (item.ImageAnimation is { } imageAnimation && property == PropertyType.PR_PLAYING)
            return !imageAnimation.Finished && !AnimationPaused(item);
        if (property == PropertyType.PR_COUNT && item.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu) return item.MenuItems.Count;
        if (item.Cinema is { } cinema)
        {
            if (property == PropertyType.PR_PLAYING) return !cinema.Clock.IsComplete && !cinema.Clock.Paused;
            if (cinema.Motion is null)
            {
                if (property == PropertyType.PR_INDEX) return (int)cinema.Frame;
                if (property == PropertyType.PR_COUNT) return (int)cinema.Timeline.DurationFrames;
            }
        }
        if (item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie)
        {
            var playback = MediaHost(item).GetPlayback(name);
            switch (property)
            {
                case PropertyType.PR_INDEX: return (int)playback.PositionMs;
                case PropertyType.PR_COUNT: return (int)playback.DurationMs;
                case PropertyType.PR_PLAYING: return playback.Playing && !playback.Paused;
                case PropertyType.PR_REPEATPOS: return (int)playback.RepeatPositionMs;
            }
        }
        if (item.TextPlayback is { } text)
        {
            switch (property)
            {
                case PropertyType.PR_TEXT: return text.GetPropertyText(this, item);
                case PropertyType.PR_INDEX: return text.DisplayOnly ? -1 : text.PageIndex;
                case PropertyType.PR_COUNT: return text.PageCount;
                case PropertyType.PR_PLAYING: return text.Playing;
                case PropertyType.PR_CARETX: return Measure(item).CaretX;
                case PropertyType.PR_CARETY: return Measure(item).CaretY;
                case PropertyType.PR_CARETHEIGHT: return Measure(item).LineHeight;
            }
        }
        if (property == PropertyType.PR_COMPOTYPE) return NativeKind(item.Kind);
        if (item.Cinema is null && property is PropertyType.PR_WIDTH or PropertyType.PR_HEIGHT)
        {
            if (item.Kind == SceneObjectKind.Caption)
            {
                var metrics = Measure(item);
                return property == PropertyType.PR_WIDTH ? metrics.Width : metrics.Height;
            }
            if (item.Kind == SceneObjectKind.CgCaption)
            {
                var layout = CgCaptionLayout.Create(item);
                return property == PropertyType.PR_WIDTH ? layout.Width : layout.Height;
            }
        }
        if (property is PropertyType.PR_WIDTH or PropertyType.PR_HEIGHT or PropertyType.PR_ORIGWIDTH or PropertyType.PR_ORIGHEIGHT && item.Kind is SceneObjectKind.Menu or SceneObjectKind.Slider or SceneObjectKind.Scrollbar or SceneObjectKind.Gauge)
        { var size = GetControlSize(item); return property is PropertyType.PR_WIDTH or PropertyType.PR_ORIGWIDTH ? size.Width : size.Height; }
        return item.Get(property);
    }
    private TextMetrics Measure(SceneObject item) => TextMeasurer.Measure(new(item.TextPlayback?.VisibleText ?? item.Get(PropertyType.PR_TEXT).AsString(),
        item.Get(PropertyType.PR_FONTNAME).AsString(), item.Get(PropertyType.PR_FONTHEIGHT).AsInt(), item.Kind == SceneObjectKind.Caption ? 0 : item.Get(PropertyType.PR_WIDTH).AsInt(), item.Get(PropertyType.PR_LINESPACE).AsInt()) { Owner = item });
    public void SetProperty(string name, PropertyType property, LmValue value)
    {
        if (!Enum.IsDefined(property)) { ReportUnimplemented("prop", ((int)property).ToString(System.Globalization.CultureInfo.InvariantCulture)); return; }
        if (Scene.Find(name) is not { } item)
        {
            if (property == PropertyType.PR_VISIBLE && previewChildren.TryGetValue(name, out var child))
                child.Owner.MenuItems[child.Index].ChildVisible = value.AsBool();
            return;
        }
        if (property.ToString().Contains("SOURCE", StringComparison.Ordinal)) RecordResourceRequest(value.AsString(), Location ?? item.Origin);
        if (property == PropertyType.PR_NAME) { Scene.Rename(item, value.AsString()); return; }
        if (property == PropertyType.PR_PARENT)
        {
            // Native SetProp resolves the name first. A missing parent leaves the old tree intact.
            var parent = SceneGraph.NormalizeRoot(value.AsString());
            if (parent is SceneGraph.FrontSurface or SceneGraph.BackSurface || Scene.Find(parent) is not null) Scene.Reparent(item, parent);
            return;
        }
        item.Set(property, value);
        if (item.ImageAnimation is { } pausedImage && property is PropertyType.PR_PAUSED or PropertyType.PR_ANIPAUSED)
            pausedImage.LastUpdate = Now;
        SetVisualProperty(item, property, value);
        SetControlProperty(item, property, value);
        if (property == PropertyType.PR_ZOOMX) item.Set(PropertyType.PR_FLOATZOOMX, value.AsFloat() / 256);
        if (property == PropertyType.PR_ZOOMY) item.Set(PropertyType.PR_FLOATZOOMY, value.AsFloat() / 256);
        if (property == PropertyType.PR_FLOATZOOMX) item.Set(PropertyType.PR_ZOOMX, (int)Math.Round(value.AsFloat() * 256));
        if (property == PropertyType.PR_FLOATZOOMY) item.Set(PropertyType.PR_ZOOMY, (int)Math.Round(value.AsFloat() * 256));
        if (property == PropertyType.PR_ANGLE) item.Set(PropertyType.PR_FLOATANGLE, value.AsFloat() * Math.Tau / 256);
        if (property == PropertyType.PR_FLOATANGLE) item.Set(PropertyType.PR_ANGLE, (int)Math.Round(value.AsFloat() * 256 / Math.Tau));
        if (property == PropertyType.PR_SOURCE) LoadObjectSource(item, value.AsString());
        if (property == PropertyType.PR_INDEX && item.ImageAnimation is { } imageAnimation)
            SetImageAnimationIndex(item, imageAnimation, value.AsInt());
        if (property == PropertyType.PR_TEXT && item.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu)
        {
            UnbindPreviewChildren(item);
            item.MenuItems.Clear(); item.MenuItems.AddRange(EventGlyph.SplitParameters(value.AsString()).Select((s, i) => new MenuItem(s, originalIndex: i)));
            item.Control.ActiveIndex = -1;
        }
        if (property == PropertyType.PR_INDEX && item.TextPlayback is not null) StartTextPage(item, value.AsInt());
        if (property == PropertyType.PR_TEXT && value.AsString().Length == 0) ClearText(item);
        if (property == PropertyType.PR_TEXTDELAY) item.TextPlayback?.SetDelayRate(value.AsInt(), Now);
        if (property is PropertyType.PR_PAUSED or PropertyType.PR_DELAY && item.Kind == SceneObjectKind.Timer) item.NextTimerTick = Now + Math.Max(0, item.Get(PropertyType.PR_DELAY).AsInt());
        if (item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie)
        {
            var host = MediaHost(item);
            if (property == PropertyType.PR_PAUSED || property == PropertyType.PR_ANIPAUSED && item.Kind == SceneObjectKind.Movie)
                host.SetPaused(name, item.Get(PropertyType.PR_PAUSED).AsBool() || item.Kind == SceneObjectKind.Movie && item.Get(PropertyType.PR_ANIPAUSED).AsBool(), Now);
            if (property == PropertyType.PR_INDEX) host.Seek(name, value.AsInt(), Now);
            // A stopping Movie has handed its media item to the fade mixer.
            if (property is PropertyType.PR_VOLUME or PropertyType.PR_BALANCE && !(item.Kind == SceneObjectKind.Movie && mediaStops.ContainsKey(name))) ApplyMediaVolume(item);
            if (property is PropertyType.PR_REPEAT or PropertyType.PR_REPEATPOS)
                host.SetRepeat(name, item.Get(PropertyType.PR_REPEAT).AsBool(), item.Properties.ContainsKey(PropertyType.PR_REPEATPOS) ? item.Get(PropertyType.PR_REPEATPOS).AsFloat() : null);
        }
        SetCinemaProperty(item, property, value);
        if (property is PropertyType.PR_PAUSED or PropertyType.PR_ANIPAUSED) RefreshCinemaPause(item);
    }
    private void LoadObjectSource(SceneObject item, string source, bool restoredSource = false, string[]? previewNames = null)
    {
        CheckMediaRevisions();
        StopCinemaSounds(item); item.Cinema = null;
        item.ImageAnimation = null;
        if (item.Kind == SceneObjectKind.PreviewMenu)
        {
            UnbindPreviewChildren(item); StopControlAnimations(item);
            StopPreviewSounds(item.PreviewSelection);
            item.PreviewMenu = null; item.PreviewSelection = null; item.MenuItems.Clear(); item.Control.ActiveIndex = -1;
        }
        if (source.Length == 0 || source.StartsWith('$')) return;
        var reads = ResourceReads;
        var resolved = reads is null ? Files?.Resolve(source) : reads.Resolve(source);
        if (resolved is null)
        {
            if (restoredSource && source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase))
                restoredMemorySources.Add(GamePath.ParseReference(source).Path);
            if (item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie) MediaHost(item).Stop(item.Name);
            else if (item.Kind != SceneObjectKind.PreviewMenu) ResetMissingImage(item);
            ReportMissingResource(source); return;
        }
        var version = item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie or SceneObjectKind.PreviewMenu ? null :
            reads is null ? Files!.VersionOf(resolved) : reads.VersionOf(resolved);
        if (version is { CompareContent: false } && imageSizes.TryGetValue(source, out var cached) && cached.Version == version)
        { SetImageSize(item, cached.Size); ResetImageAnimation(item, source, cached.Size.Count); return; }
        var bytes = resolved.IsFrameSequence ? null : Files!.ReadAllBytes(resolved);
        if (item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie)
        {
            if (item.Kind == SceneObjectKind.Movie) LoadMovie(item, source, bytes!, resolved.Layer);
            else
            {
                item.MidiSound = bytes!.AsSpan().StartsWith("MThd"u8);
                Audio.Load(item.Name, source, bytes, Now);
            }
            // Replacing PR_SOURCE creates a fresh host track even when the scene object survives.
            if (!(item.Kind == SceneObjectKind.Movie && mediaStops.ContainsKey(item.Name))) ApplyMediaVolume(item);
            return;
        }
        if (item.Kind == SceneObjectKind.PreviewMenu)
        {
            var menu = LpmReader.Read(bytes!, Expressions.Encoding.GameEncoding);
            var groups = new HashSet<int>();
            item.MenuItems.AddRange(menu.Buttons.Select((b, i) => new MenuItem(b.Name, b.Group, i)
            { Selected = b.Group > 0 && groups.Add(b.Group), ImagePhase = b.Group != 0 ? PreviewImagePhase.GroupChange : PreviewImagePhase.Base }));
            item.PreviewMenu = menu; BindPreviewChildren(item, previewNames);
            item.Set(PropertyType.PR_WIDTH, menu.Width); item.Set(PropertyType.PR_HEIGHT, menu.Height); return;
        }
        if (item.Kind == SceneObjectKind.Particle && bytes!.AsSpan().StartsWith("LiveMotion"u8))
        {
            InitializeVisual(item);
            item.Visual!.ParticleMotionSource = new(LiveMaker.Core.Formats.Lmt.LmtReader.Read(bytes, Expressions.Encoding.GameEncoding),
                path => CinemaImageMetadata(SceneCinema.ResolveResource(source, path)));
            return;
        }
        if (bytes is not null && (bytes.AsSpan().StartsWith("LiveCinema"u8) || bytes.AsSpan().StartsWith("LiveMotion"u8)))
        {
            LoadCinema(item, source, bytes); return;
        }
        MediaFrameInfo? suppliedInfo = null;
        if (item.Kind is SceneObjectKind.Image or SceneObjectKind.Tile or SceneObjectKind.Button or SceneObjectKind.Box or
            SceneObjectKind.CgCaption or SceneObjectKind.Particle or SceneObjectKind.MapImage)
        {
            suppliedInfo = MediaFrameInfoProvider?.Invoke(source);
            if (suppliedInfo is null && resolved.IsFrameSequence)
                suppliedInfo = Files!.ReadImageInfo(resolved, Expressions.Encoding.GameEncoding);
            if (suppliedInfo is { } replacementInfo && (resolved.Layer is GameFileLayer.Translation or GameFileLayer.AssetPack) &&
                Files!.GetMediaFit(source) != MediaFitMode.Native && Files.ResolveOriginal(source, reads) is { } original && Files.ReadImageInfo(original, Expressions.Encoding.GameEncoding) is { } originalInfo)
                suppliedInfo = replacementInfo with { Width = originalInfo.Width, Height = originalInfo.Height };
        }
        (int Width, int Height, int Count) size;
        if (suppliedInfo is { } providerInfo)
        {
            size = (providerInfo.Width, providerInfo.Height, providerInfo.Count);
        }
        else if (bytes is { } payload && payload.AsSpan().StartsWith("Gale"u8))
        {
            var gal = GalDecoder.ReadMetadata(payload, Expressions.Encoding.GameEncoding); size = (gal.Width, gal.Height, gal.Frames.Count);
        }
        else if (bytes is { } standard && item.Kind is (SceneObjectKind.Image or SceneObjectKind.Tile or SceneObjectKind.Button or SceneObjectKind.Box or SceneObjectKind.CgCaption or SceneObjectKind.Particle or SceneObjectKind.MapImage))
        {
            var image = StandardImageCodec.Decode(standard); size = (image.Width, image.Height, 1);
        }
        else { ReportUnimplemented("media", source); return; }
        if (version is { CompareContent: false } known) imageSizes[source] = (known, size);
        SetImageSize(item, size);
        ResetImageAnimation(item, source, size.Count);
    }
    private static void SetImageSize(SceneObject item, (int Width, int Height, int Count) size)
    {
        item.Set(PropertyType.PR_ORIGWIDTH, size.Width); item.Set(PropertyType.PR_ORIGHEIGHT, size.Height);
        if (item.Kind is not (SceneObjectKind.Tile or SceneObjectKind.Slider or SceneObjectKind.Scrollbar or SceneObjectKind.Gauge or SceneObjectKind.Particle))
        { item.Set(PropertyType.PR_WIDTH, size.Width); item.Set(PropertyType.PR_HEIGHT, size.Height); }
        item.Set(PropertyType.PR_COUNT, size.Count);
    }
    private bool AnimationPaused(SceneObject item) => item.Get(PropertyType.PR_PAUSED).AsBool()
        || item.Get(PropertyType.PR_ANIPAUSED).AsBool() || Scene.InCabinet(item);
    private void ResetImageAnimation(SceneObject item, string source, int count)
    {
        if (item.Kind != SceneObjectKind.Image)
        {
            item.ImageAnimation = null;
            return;
        }
        item.ImageAnimation = count > 1 ? new ImageAnimationState(source, Now, item.ImageDelayExpression) : null;
        if (item.ImageAnimation is null) item.Set(PropertyType.PR_INDEX, 0);
    }
    private void UpdateImageAnimation(SceneObject item)
    {
        if (item.ImageAnimation is not { } animation) return;
        long delta = Math.Max(0, Now - animation.LastUpdate); animation.LastUpdate = Now;
        if (AnimationPaused(item) || animation.Finished) return;
        var durations = VisualFrameDurations(animation.Source);
        if (durations.Length < 2) return;
        long total = durations.Sum(d => (long)d);
        long position = animation.ElapsedMs += delta;
        if (!item.Get(PropertyType.PR_REPEAT).AsBool())
        {
            if (position >= total)
            {
                item.Set(PropertyType.PR_INDEX, durations.Length - 1); animation.Frame = durations.Length - 1; animation.Finished = true;
                if (item.Get(PropertyType.PR_AUTOSCRAP).AsBool()) Scene.Delete(item.Name);
                else if (!animation.EndRaised)
                { animation.EndRaised = true; QueueObjectEvent(item, PropertyType.PR_ONPLAYEND); }
                return;
            }
        }
        else
        {
            if (position >= total && !animation.RepeatDelayEvaluated)
            {
                animation.RepeatDelayMs = Math.Max(0, animation.DelayExpression is { Operations.Count: > 0 } expression
                    ? Expressions.Evaluator.Evaluate(expression).AsInt() : item.Get(PropertyType.PR_DELAY).AsInt());
                animation.RepeatDelayEvaluated = true;
            }
            long cycle = total + animation.RepeatDelayMs;
            if (position >= cycle)
            {
                position %= Math.Max(1, cycle); animation.ElapsedMs = position; animation.RepeatDelayEvaluated = false; animation.RepeatDelayMs = 0;
                if (position >= total)
                { item.Set(PropertyType.PR_INDEX, durations.Length - 1); animation.Frame = durations.Length - 1; return; }
            }
            else if (position >= total)
            { item.Set(PropertyType.PR_INDEX, durations.Length - 1); animation.Frame = durations.Length - 1; return; }
        }
        int frame = 0; long within = position;
        while (frame < durations.Length - 1 && within >= durations[frame]) within -= durations[frame++];
        animation.Frame = frame; item.Set(PropertyType.PR_INDEX, frame);
    }
    private void SetImageAnimationIndex(SceneObject item, ImageAnimationState animation, int value)
    {
        var durations = VisualFrameDurations(animation.Source);
        int frame = Math.Clamp(value, 0, Math.Max(0, durations.Length - 1));
        animation.Frame = frame; animation.ElapsedMs = durations.Take(frame).Sum(d => (long)d); animation.LastUpdate = Now;
        animation.Finished = !item.Get(PropertyType.PR_REPEAT).AsBool() && frame == durations.Length - 1;
        animation.EndRaised = false; animation.RepeatDelayEvaluated = false; animation.RepeatDelayMs = 0;
    }
    private void RestartImageAnimation(SceneObject item)
    {
        if (item.ImageAnimation is not { } animation)
        {
            if (item.Kind == SceneObjectKind.Image) item.Set(PropertyType.PR_INDEX, 0);
            return;
        }
        animation.ElapsedMs = 0; animation.LastUpdate = Now; animation.Frame = 0; animation.Finished = false;
        animation.EndRaised = false; animation.RepeatDelayEvaluated = false; animation.RepeatDelayMs = 0;
        item.Set(PropertyType.PR_ANIPAUSED, false); item.Set(PropertyType.PR_INDEX, 0);
    }
    private void UpdateObjects()
    {
        foreach (var stopped in mediaStops.Where(p => p.Value <= Now && (Scene.Find(p.Key) is not { } item || !Scene.InCabinet(item))).Select(p => p.Key).ToArray()) { Scene.Delete(stopped); mediaStops.Remove(stopped); }
        foreach (var item in Scene.Objects.OrderBy(o => o.Order).ToArray())
        {
            if (Scene.Find(item.Name) != item) continue;
            UpdateImageAnimation(item);
            if (Scene.Find(item.Name) != item) continue;
            UpdateVisual(item);
            if (Scene.Find(item.Name) != item) continue;
            if (item.Kind != SceneObjectKind.Button) UpdateCinema(item);
            UpdatePreviewSelection(item);
            if (Scene.Find(item.Name) != item) continue;
            if (Scene.InCabinet(item)) continue;
            UpdateControl(item);
            if (Scene.Find(item.Name) != item) continue;
            if (!item.Get(PropertyType.PR_PAUSED).AsBool())
            {
                if (item.Kind == SceneObjectKind.Timer && Now >= item.NextTimerTick)
                {
                    QueueObjectEvent(item, PropertyType.PR_ONNOTIFY);
                    item.NextTimerTick = Now + Math.Max(1, item.Get(PropertyType.PR_DELAY).AsInt());
                    if (item.Get(PropertyType.PR_AUTOSCRAP).AsBool()) Scene.Delete(item.Name);
                }
                else if (item.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie)
                {
                    var playback = MediaHost(item).GetPlayback(item.Name);
                    var playing = playback.Playing;
                    if (item.MediaWasPlaying && !playing && !playback.Paused && !item.Get(PropertyType.PR_REPEAT).AsBool())
                    {
                        if (item.Get(PropertyType.PR_AUTOSCRAP).AsBool()) { Scene.Delete(item.Name); continue; }
                        QueueObjectEvent(item, PropertyType.PR_ONPLAYEND);
                    }
                    if (!playback.Paused) item.MediaWasPlaying = playing;
                }
                if (item.TextPlayback is { } text)
                {
                    var previousLocation = Location; Location = text.Origin;
                    text.Advance(this, item); Location = previousLocation;
                }
                QueueObjectEvent(item, PropertyType.PR_ONIDLE);
            }
        }
    }
    /// <summary>Headless convenience input. Real hosts may use hit testing and QueueObjectEvent directly.</summary>
    public void AutoInput(int choice = 0) => AutoInputCore((_, _) => choice, null);
    public void AutoInput(TraceChoiceStrategy strategy) => AutoInputCore((_, items) => strategy.Select(items), strategy.Accept);
    /// <summary>Called immediately before a headless menu activation. The callback may capture a checkpoint.</summary>
    public void AutoInput(Func<SceneObject, IReadOnlyList<MenuItem>, int> choose) => AutoInputCore(choose, null);
    private void AutoInputCore(Func<SceneObject, IReadOnlyList<MenuItem>, int> choose, Action? accepted)
    {
        Input.LeftDown = !Input.LeftDown;
        if (!Input.LeftDown)
        {
            if (autoPressedButton is { } pressed)
            {
                ReleaseControl(pressed);
                if (IsInputAvailable(pressed)) { QueueObjectEvent(pressed, PropertyType.PR_ONLBTNUP); ActivateButton(pressed); }
                autoPressedButton = null;
            }
            return;
        }
        Input.LeftClick = true;
        var menu = Scene.Objects.Where(o => o.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu && Scene.InPrimary(o) && o.Get(PropertyType.PR_VISIBLE).AsBool()
            && !Scene.InCabinet(o) && !IsMenuAwaitingOpening(o)
            && (o.Kind == SceneObjectKind.Menu || o.Get(PropertyType.PR_HANDLEKEY).AsBool())
            && !o.Get(PropertyType.PR_PAUSED).AsBool() && o.MenuItems.Any(i => i.Enabled && i.ImageVisible) && o.Get(PropertyType.PR_ONSELECT).AsString().Length != 0).MaxBy(o => o.Order);
        var button = Scene.Objects.Where(o => o.Kind == SceneObjectKind.Button && IsInputAvailable(o)
            && (o.Get(PropertyType.PR_ONNOTIFY).AsString().Length > 0 || o.Get(PropertyType.PR_ONLBTNDOWN).AsString().Length > 0 || o.Get(PropertyType.PR_ONLBTNUP).AsString().Length > 0)
            && ContainsCenter(o)).MaxBy(o => o.Order);
        if (button is not null && (menu is null || button.Order > menu.Order))
        {
            Input.MouseX = Width / 2; Input.MouseY = Height / 2;
            autoPressedButton = button; PressControl(button); QueueObjectEvent(button, PropertyType.PR_ONLBTNDOWN); return;
        }
        if (menu is not null)
        {
            // A completed selection animation can precede script cleanup by several frames.
            // Automation sends one activation per menu presentation instead of double-clicking it.
            var text = menu.Get(PropertyType.PR_TEXT).AsString(); var source = menu.Get(PropertyType.PR_SOURCE).AsString();
            if (menu == autoSelectedMenu && text == autoSelectedText && source == autoSelectedSource) return;
            if (menu.PreviewSelection is { Complete: false }) return;
            int selection = choose(menu, menu.MenuItems.Where(i => i.Enabled && i.ImageVisible).ToArray());
            if (selection >= 0 && SelectMenu(menu.Name, selection))
            { autoSelectedMenu = menu; autoSelectedText = text; autoSelectedSource = source; accepted?.Invoke(); }
            return;
        }
        autoSelectedMenu = null;
        var message = Scene.Objects.Where(o => o.TextPlayback is not null && !Scene.InCabinet(o)).MaxBy(o => o.Order);
        if (message is null) return;
        AdvanceText(message);
        bool ContainsCenter(SceneObject item)
        {
            var (x, y) = Scene.Position(item);
            return Width / 2 >= x && Height / 2 >= y && Width / 2 < x + item.Get(PropertyType.PR_WIDTH).AsInt()
                && Height / 2 < y + item.Get(PropertyType.PR_HEIGHT).AsInt();
        }
    }
    /// <summary>Shared mouse/keyboard activation, including the no-novel-system fallback.</summary>
    public void AdvanceText(SceneObject message)
    {
        QueueObjectEvent(message, PropertyType.PR_ONLBTNDOWN);
        // Novel-system idle/click handlers own activation. Do not also advance the same input in the host.
        if (message.Get(PropertyType.PR_ONIDLE).AsString().Length > 0 || message.Get(PropertyType.PR_ONLBTNDOWN).AsString().Length > 0) return;
        if (message.TextPlayback is not { Finished: false, DisplayOnly: false } page) return;
        if (message.Get(PropertyType.PR_TEXTPAUSED).AsBool()) { message.Set(PropertyType.PR_TEXTPAUSED, false); return; }
        if (page.AtPageBoundary && message.Get(PropertyType.PR_ONPLAYEND).AsString().Length == 0)
        {
            if (page.PageIndex + 1 < page.PageCount) StartTextPage(message, page.PageIndex + 1); else page.Finish();
        }
        else if (page.Playing) page.RevealPage(Now);
    }
    public bool SelectMenu(string name, int choice)
    {
        if (Scene.Find(name) is not { } menu || Scene.InCabinet(menu)) return false;
        if (menu.PreviewSelection is { Complete: false }) return false;
        var available = menu.MenuItems.Select((item, index) => (item, index)).Where(p => p.item.Enabled && p.item.ImageVisible).ToArray();
        if (available.Length == 0) return false;
        return ActivateMenuItem(name, available[Math.Clamp(choice, 0, available.Length - 1)].index);
    }
    private void CloseMenu(string name)
    {
        if (Scene.Find(name) is not { } item) return;
        if (item.Control.Phase is MenuPhase.Closing or MenuPhase.Closed) return;
        QueueObjectEvent(item, PropertyType.PR_ONCLOSING);
        item.Control.Phase = MenuPhase.Closing; item.Control.PhaseUntil = Now + Math.Max(0, item.Get(PropertyType.PR_DELAY).AsInt());
        if (item.Control.PhaseUntil == Now) { item.Control.Phase = MenuPhase.Closed; QueueObjectEvent(item, PropertyType.PR_ONCLOSED); Scene.Delete(name); }
    }
    private static int NativeKind(SceneObjectKind kind) => (int)kind;
}

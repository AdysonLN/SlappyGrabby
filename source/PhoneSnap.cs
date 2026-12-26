using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.IoC;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

// The shutter: a picture of just the shot - what's inside the frame, no black edges, none of any plugin's windows (it's
// taken before they're drawn), the game's own UI put away for the moment it takes. The text on the shot is drawn back on
// it. Saved as a PNG in your pictures, and copied: ready to paste.
public sealed partial class Plugin {
    [PluginService] public static ITextureReadbackProvider Readback { get; private set; } = null!;

    private const int SnapWait = 5;                        // (frames for the game's UI to be gone)
    private static readonly Guid SnapPng = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private int snapFrames = -1;                           // (-1: no picture being taken)
    private bool snapHidUi, snapToldWhere;
    private Task<IDalamudTextureWrap>? snapTaken;
    private volatile string? snapFailed;
    private volatile bool snapSaved;
    private float snapFlash;
    private IDalamudTextureWrap? snapWhite;                // (one white pixel: the text's bar is drawn with it)

    private static string SnapFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SlappyGrabby");
    private bool Snapping => snapFrames >= 0;

    /// <summary>Take a picture of the shot (the phone out).</summary>
    internal void TakePhonePhoto() {
        if(!phoneUp || Snapping) return;
        EndPhoneText();
        snapFrames = 0;
        snapHidUi = !GameGui.GameUiHidden;
        if(snapHidUi) SnapUi(false);
    }

    internal static unsafe void SnapUi(bool show) {
        var ui = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
        if(ui == null) return;
        // (not its "shortcuts": with those off the game takes commands as unavailable)
        ui->ToggleUi(FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Hud | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Nameplates |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Chat | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.ActionBars |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.TargetInfo, show, true);
    }

    private void SnapUiBack() {
        if(!snapHidUi) return;
        snapHidUi = false;
        SnapUi(true);
    }

    /// <summary>(UI, every frame - the phone out or not) the picture being taken, a step at a time.</summary>
    private void StepPhoneSnap() {
        if(snapFailed is { } why) { snapFailed = null; Say($"[Slappy & Grabby] The photo: {why}"); }
        if(snapSaved) {
            snapSaved = false;
            if(!snapToldWhere) { snapToldWhere = true; Say("[Slappy & Grabby] Photo copied, and saved in your Pictures, in the SlappyGrabby folder. (Right-click Capture to open it.)"); }
        }
        if(photoAsked) { photoAsked = false; TakePhonePhoto(); }
        if(!Snapping) return;
        try {
            if(!phoneUp && snapTaken == null) { snapFrames = -1; SnapUiBack(); return; }
            snapFrames++;
            if(snapTaken == null) {
                if(snapFrames < SnapWait) return;
                var viewport = ImGui.GetMainViewport();
                var (min, max) = PhoneShotOnScreen();
                snapTaken = Textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs {
                    ViewportId = viewport.ID, TakeBeforeImGuiRender = true, KeepTransparency = false,
                    Uv0 = Vector2.Clamp((min - viewport.Pos) / viewport.Size, Vector2.Zero, Vector2.One),
                    Uv1 = Vector2.Clamp((max - viewport.Pos) / viewport.Size, Vector2.Zero, Vector2.One),
                }, "phone photo");
                return;
            }
            if(!snapTaken.IsCompleted) {
                if(snapFrames < 300) return;
                throw new TimeoutException("the screen wasn't given in time");
            }
            var taken = snapTaken;
            snapTaken = null;
            snapFrames = -1;
            SnapUiBack();
            snapFlash = 1;
            soundPlayer.PlaySound("shutter", null, .8f);
            SavePhoto(PhotoWithText(taken.GetAwaiter().GetResult()));
        } catch(Exception ex) {
            snapFrames = -1;
            snapTaken = null;
            SnapUiBack();
            Log.Error(ex, "[phone] the photo");
            snapFailed = "couldn't be taken - " + ex.GetBaseException().Message;
        }
    }

    /// <summary>The picture with the text drawn on it, as it's on the screen (none: the picture itself).</summary>
    private unsafe IDalamudTextureWrap PhotoWithText(IDalamudTextureWrap photo) {
        if(!phoneTextOn || phoneText.Length == 0) return photo;
        snapWhite ??= Textures.CreateFromRaw(RawImageSpecification.Rgba32(1, 1), new byte[] { 255, 255, 255, 255 }, "phone photo white");
        var size = photo.Size;
        var whole = Textures.CreateDrawListTexture("phone photo with text");
        var list = ImGui.ImDrawList(ImGui.GetDrawListSharedData());
        try {
            whole.Size = size;
            whole.ClearColor = new Vector4(0, 0, 0, 1);
            list._ResetForNewFrame();
            list.PushClipRect(Vector2.Zero, size, false);
            list.AddImage(photo.Handle, Vector2.Zero, size);
            PaintPhoneText(list, Vector2.Zero, size, false, snapWhite.Handle);
            list.PopClipRect();
            whole.Draw(list, Vector2.Zero, Vector2.One);
            photo.Dispose();
            return whole;
        } catch(Exception ex) {
            // (without its text rather than not at all)
            Log.Error(ex, "[phone] the photo's text");
            whole.Dispose();
            return photo;
        } finally { list.Destroy(); }
    }

    private void SavePhoto(IDalamudTextureWrap photo) {
        var folder = SnapFolder;
        var name = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture) + ".png";
        var png = Readback.GetSupportedImageEncoderInfos().FirstOrDefault(i => i.Extensions.Contains(".png", StringComparer.OrdinalIgnoreCase))?.ContainerGuid ?? SnapPng;
        Background.Surely("photo saved", async () => {
            // (saved first: both are read off the card as a frame's drawn, and none is while it's unloading. The file's is with the next one, the copy's
            // not before the file's written. Unloaded before that frame: Dalamud, which has the picture, writes the file once we're gone, so it isn't
            // waited for - nor is the picture let go of here, it's still to be read)
            var saved = false;
            try {
                Directory.CreateDirectory(folder);
                await Readback.SaveToFileAsync(photo, png, Path.Combine(folder, name), leaveWrapOpen: true).WaitAsync(Background.Stopping).ConfigureAwait(false);
                saved = true;
            } catch(OperationCanceledException) when(Background.Stopping.IsCancellationRequested) { return; }
            catch(Exception ex) {
                Log.Error(ex, "[phone] saving the photo");
                snapFailed = "couldn't be saved - " + ex.GetBaseException().Message;
            }
            if(Background.Stopping.IsCancellationRequested) { photo.Dispose(); return; }
            // (it can't be: something else has the clipboard open, say)
            try { await Readback.CopyToClipboardAsync(photo, Path.GetFileNameWithoutExtension(name)).WaitAsync(Background.Stopping).ConfigureAwait(false); }   // (it lets go of the picture itself)
            catch(OperationCanceledException) when(Background.Stopping.IsCancellationRequested) { }
            catch(Exception ex) { Log.Error(ex, "[phone] copying the photo"); if(saved) snapFailed = "it's saved, but couldn't be copied - " + ex.GetBaseException().Message; }
            snapSaved = saved;
        });
    }

    /// <summary>The blink of white on the shot as it's taken.</summary>
    private void DrawPhoneFlash() {
        if(snapFlash <= 0) return;
        var (min, max) = PhoneShotOnScreen();
        ImGui.GetBackgroundDrawList().AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, snapFlash * snapFlash * .85f)));
        snapFlash -= Math.Clamp(ImGui.GetIO().DeltaTime, 0, .1f) / .3f;
    }

    // ---- the button, and Space held

    private const double PhotoHold = 1;                    // (seconds Space is held for a photo)
    private const double PhotoTap = .3;                    // (let go sooner than this: a jump, as ever)
    private double photoKeyAt = -1;                        // (since when Space is held; -1: it isn't)
    private bool photoKeyWas, photoKeySpent;
    private volatile bool photoAsked;
    private volatile float photoHeld;                      // (how far into the hold: 0 to 1)

    /// <summary>Every game tick, before the game reads its keys: Space with the phone out. Held a second: a photo. A tap
    /// still jumps - as it's let go, or you'd be in the air on every photo. (Swimming, mounted: the game's as well.)</summary>
    private unsafe void PhotoKeyTick() {
        const Dalamud.Game.ClientState.Keys.VirtualKey space = Dalamud.Game.ClientState.Keys.VirtualKey.SPACE;
        var ours = phoneUp && config.Enabled && !typingNow && CapturingKey == 0 && !FightActive && GameInFront() && ModsDown() == 0;
        if(ours) foreach(var combo in combosSet) if(SplitCombo(combo).Key == space) { ours = false; break; }   // (a key of yours already)
        var down = (GetAsyncKeyState((int)space) & 0x8000) != 0;
        if(!ours) { photoKeyAt = -1; photoHeld = 0; photoKeyWas = down; return; }
        var now = PhoneClock;
        if(down && !photoKeyWas) { photoKeyAt = now; photoKeySpent = false; }
        var kept = SelfSwim() == 0 && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight];
        if(photoKeyAt >= 0) {
            var held = now - photoKeyAt;
            if(down) {
                if(kept && Keys.IsVirtualKeyValid(space) && Keys[space]) Keys[space] = false;
                if(!photoKeySpent && held >= PhotoHold) { photoKeySpent = true; photoAsked = true; }
            } else {
                if(kept && !photoKeySpent && held < PhotoTap)
                    FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance()->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);   // (Jump)
                photoKeyAt = -1;
            }
            photoHeld = photoKeyAt < 0 || photoKeySpent ? 0 : (float)Math.Clamp((held - PhotoTap) / (PhotoHold - PhotoTap), 0, 1);
        }
        photoKeyWas = down;
    }

    /// <summary>The shutter: over the zoom, on its left (no room there: under the bar). It fills as Space is held.</summary>
    private float DrawPhotoButton(Vector2 bar, Vector2 barSize, float top, ImGuiViewportPtr viewport, float pad, float height, bool zoomUnder) {
        var scale = UiScale;
        var gap = 5 * scale;
        var px = MathF.Round(ImGui.GetFontSize() * 1.08f);
        var font = SharpFonts.For(px);
        var iconFont = SharpFonts.For(px, true);
        var icon = FontAwesomeIcon.Camera.ToIconString();
        const string text = "Capture";
        var iconSize = Measure(iconFont, px, icon);
        var textSize = Measure(font, px, text);
        var size = new Vector2(MathF.Ceiling(iconSize.X + textSize.X + 8 * scale + 2 * 15 * scale), MathF.Ceiling(height * 1.15f));
        var at = new Vector2(MathF.Round(bar.X + (barSize.X - size.X) / 2), MathF.Round(top - size.Y - gap));
        if(at.Y < viewport.Pos.Y) at.Y = bar.Y + barSize.Y + gap + (zoomUnder ? PhoneZoomTall(pad, height) + gap : 0);
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if(ImGui.Begin("##slappyphonephoto", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.SetCursorPos(Vector2.Zero);
            if(ImGui.InvisibleButton("##photo", size)) TakePhonePhoto();
            var hovered = ImGui.IsItemHovered();
            var pressed = ImGui.IsItemActive();
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) OpenPhotos();
            if(hovered) PluginTip.Text("Hold Space to capture. The photo is saved and copied.\nRight-click for the folder.");
            var draw = ImGui.GetWindowDrawList();
            var max = at + size;
            var round = 9 * scale;
            uint Colour(float r, float g, float b, float a = 1) => ImGui.GetColorU32(new Vector4(r, g, b, a));
            draw.AddRectFilled(at, max, pressed || Snapping ? Colour(.34f, .22f, .55f) : hovered ? Colour(.54f, .4f, .8f) : Colour(.43f, .29f, .68f), round);
            var held = photoHeld;
            if(held > 0) {
                draw.PushClipRect(at, new Vector2(at.X + size.X * held, max.Y), true);
                draw.AddRectFilled(at, max, Colour(.72f, .58f, 1), round);
                draw.PopClipRect();
            }
            draw.AddRect(at, max, Colour(1, 1, 1, .16f), round, ImDrawFlags.None, scale);
            var x = at.X + (size.X - iconSize.X - textSize.X - 8 * scale) / 2;
            var middle = at.Y + size.Y / 2;
            draw.AddText(iconFont, px, new Vector2(MathF.Round(x), MathF.Round(middle - iconSize.Y / 2)), 0xFFFFFFFF, icon);
            draw.AddText(font, px, new Vector2(MathF.Round(x + iconSize.X + 8 * scale), MathF.Round(middle - textSize.Y / 2)), 0xFFFFFFFF, text);
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
        return at.Y;
    }

    internal static void OpenPhotos() {
        try {
            Directory.CreateDirectory(SnapFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = SnapFolder, UseShellExecute = true });
        } catch(Exception ex) { Log.Error(ex, "[phone] the photos' folder"); }
    }

    private void StopPhoneSnap() {
        SnapUiBack();
        snapFrames = -1;
        snapWhite?.Dispose();
        snapWhite = null;
    }
}

using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace GrabbySlappy;

// The shutter: a picture of just the shot - what's inside the frame, no black edges, none of any plugin's windows (it's
// taken before they're drawn), the game's own UI put away for the moment it takes. The text on the shot is drawn back on
// it. Saved as a PNG in your pictures, and copied: ready to paste.
public sealed partial class Plugin {
    private const int SnapWait = 5;                        // (frames for the game's UI to be gone)
    private static readonly Guid SnapPng = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private int snapFrames = -1;                           // (-1: no picture being taken)
    private bool snapHidUi, snapToldWhere;
    private Task<IDalamudTextureWrap>? snapTaken;
    private volatile string? snapFailed;
    private volatile bool snapSaved;
    private float snapFlash;
    private volatile bool photoAsked;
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
            soundPlayer.Play("shutter", null, .8f);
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

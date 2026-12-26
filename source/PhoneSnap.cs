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
/// <param name="mayTake">The phone's out.</param>
/// <param name="shot">Where the shot is on the screen.</param>
internal sealed class PhoneSnap(Func<bool> mayTake, Func<(Vector2 Min, Vector2 Max)> shot, PhoneCaption caption, Sounds sounds) {
    private const int Wait = 5;                        // (frames for the game's UI to be gone)
    private static readonly Guid Png = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private int frames = -1;                           // (-1: no picture being taken)
    private bool hidUi, toldWhere;
    private Task<IDalamudTextureWrap>? taking;
    private volatile string? failed;
    private volatile bool saved;
    private float flash;
    private volatile bool asked;
    private IDalamudTextureWrap? white;                // (one white pixel: the text's bar is drawn with it)

    private static string PhotosFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SlappyGrabby");
    internal bool Taking => frames >= 0;
    /// <summary>One in the next frame drawn (from any thread).</summary>
    internal void Ask() => asked = true;

    /// <summary>Take a picture of the shot (the phone out).</summary>
    internal void Take() {
        if(!mayTake() || Taking) return;
        caption.End();
        frames = 0;
        hidUi = !GameGui.GameUiHidden;
        if(hidUi) GameUi(false);
    }

    private static unsafe void GameUi(bool show) {
        var ui = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
        if(ui == null) return;
        // (not its "shortcuts": with those off the game takes commands as unavailable)
        ui->ToggleUi(FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Hud | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Nameplates |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Chat | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.ActionBars |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.TargetInfo, show, true);
    }

    private void GameUiBack() {
        if(!hidUi) return;
        hidUi = false;
        GameUi(true);
    }

    /// <summary>(UI, every frame - the phone out or not) the picture being taken, a step at a time.</summary>
    internal void Step() {
        if(failed is { } why) { failed = null; Say($"[Slappy & Grabby] The photo: {why}"); }
        if(saved) {
            saved = false;
            if(!toldWhere) { toldWhere = true; Say("[Slappy & Grabby] Photo copied, and saved in your Pictures, in the SlappyGrabby folder. (Right-click Capture to open it.)"); }
        }
        if(asked) { asked = false; Take(); }
        if(!Taking) return;
        try {
            if(!mayTake() && taking == null) { frames = -1; GameUiBack(); return; }
            frames++;
            if(taking == null) {
                if(frames < Wait) return;
                var viewport = ImGui.GetMainViewport();
                var (min, max) = shot();
                taking = Textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs {
                    ViewportId = viewport.ID, TakeBeforeImGuiRender = true, KeepTransparency = false,
                    Uv0 = Vector2.Clamp((min - viewport.Pos) / viewport.Size, Vector2.Zero, Vector2.One),
                    Uv1 = Vector2.Clamp((max - viewport.Pos) / viewport.Size, Vector2.Zero, Vector2.One),
                }, "phone photo");
                return;
            }
            if(!taking.IsCompleted) {
                if(frames < 300) return;
                throw new TimeoutException("the screen wasn't given in time");
            }
            var taken = taking;
            taking = null;
            frames = -1;
            GameUiBack();
            flash = 1;
            sounds.Play("shutter", null, .8f);
            Save(WithText(taken.GetAwaiter().GetResult()));
        } catch(Exception ex) {
            frames = -1;
            taking = null;
            GameUiBack();
            Log.Error(ex, "[phone] the photo");
            failed = "couldn't be taken - " + ex.GetBaseException().Message;
        }
    }

    /// <summary>The picture with the text drawn on it, as it's on the screen (none: the picture itself).</summary>
    private unsafe IDalamudTextureWrap WithText(IDalamudTextureWrap photo) {
        if(caption.OnPhoto() is not { } paint) return photo;
        white ??= Textures.CreateFromRaw(RawImageSpecification.Rgba32(1, 1), new byte[] { 255, 255, 255, 255 }, "phone photo white");
        var size = photo.Size;
        var whole = Textures.CreateDrawListTexture("phone photo with text");
        var list = ImGui.ImDrawList(ImGui.GetDrawListSharedData());
        try {
            whole.Size = size;
            whole.ClearColor = new Vector4(0, 0, 0, 1);
            list._ResetForNewFrame();
            list.PushClipRect(Vector2.Zero, size, false);
            list.AddImage(photo.Handle, Vector2.Zero, size);
            paint(list, size, white.Handle);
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

    private void Save(IDalamudTextureWrap photo) {
        var folder = PhotosFolder;
        var name = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture) + ".png";
        var png = Readback.GetSupportedImageEncoderInfos().FirstOrDefault(i => i.Extensions.Contains(".png", StringComparer.OrdinalIgnoreCase))?.ContainerGuid ?? Png;
        Background.Surely("photo saved", async () => {
            // (saved first: both are read off the card as a frame's drawn, and none is while it's unloading. The file's is with the next one, the copy's
            // not before the file's written. Unloaded before that frame: Dalamud, which has the picture, writes the file once we're gone, so it isn't
            // waited for - nor is the picture let go of here, it's still to be read)
            var onDisk = false;
            try {
                Directory.CreateDirectory(folder);
                await Readback.SaveToFileAsync(photo, png, Path.Combine(folder, name), leaveWrapOpen: true).WaitAsync(Background.Stopping).ConfigureAwait(false);
                onDisk = true;
            } catch(OperationCanceledException) when(Background.Stopping.IsCancellationRequested) { return; }
            catch(Exception ex) {
                Log.Error(ex, "[phone] saving the photo");
                failed = "couldn't be saved - " + ex.GetBaseException().Message;
            }
            if(Background.Stopping.IsCancellationRequested) { photo.Dispose(); return; }
            // (it can't be: something else has the clipboard open, say)
            try { await Readback.CopyToClipboardAsync(photo, Path.GetFileNameWithoutExtension(name)).WaitAsync(Background.Stopping).ConfigureAwait(false); }   // (it lets go of the picture itself)
            catch(OperationCanceledException) when(Background.Stopping.IsCancellationRequested) { }
            catch(Exception ex) { Log.Error(ex, "[phone] copying the photo"); if(onDisk) failed = "it's saved, but couldn't be copied - " + ex.GetBaseException().Message; }
            saved = onDisk;
        });
    }

    /// <summary>The blink of white on the shot as it's taken.</summary>
    internal void DrawFlash() {
        if(flash <= 0) return;
        var (min, max) = shot();
        ImGui.GetBackgroundDrawList().AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, flash * flash * .85f)));
        flash -= Math.Clamp(ImGui.GetIO().DeltaTime, 0, .1f) / .3f;
    }

    internal static void OpenFolder() {
        try {
            Directory.CreateDirectory(PhotosFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = PhotosFolder, UseShellExecute = true });
        } catch(Exception ex) { Log.Error(ex, "[phone] the photos' folder"); }
    }

    internal void Off() {
        GameUiBack();
        frames = -1;
        white?.Dispose();
        white = null;
    }
}

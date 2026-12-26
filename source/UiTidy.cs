using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Something threw half way through drawing: what it had open is shut, what it had pushed is taken back. Left as it was, the icon font stayed on for
// good - every letter of every window an icon - and what was drawn after it went into a window that wasn't its own.
internal static unsafe class UiTidy {
    /// <summary>How much is open and pushed.</summary>
    internal readonly record struct Was(int Windows, int Fonts, int Colours, int Vars, int Ids, bool Fine);

    internal static Was Now() {
        var ui = ImGui.GetCurrentContext();
        if(ui.IsNull || !ui.Initialized) return default;
        return new(ui.CurrentWindowStack.Size, ui.FontStack.Size, ui.ColorStack.Size, ui.StyleVarStack.Size, ui.CurrentWindow.IsNull ? 0 : ui.CurrentWindow.IDStack.Size, true);
    }

    /// <summary>Back to that. False: there was nothing to do.</summary>
    internal static bool Back(in Was was) {
        var ui = ImGui.GetCurrentContext();
        if(!was.Fine || ui.IsNull || Now() == was) return false;
        while(ui.FontStack.Size > was.Fonts) ImGui.PopFont();
        for(var i = 0; ui.CurrentWindowStack.Size > Math.Max(was.Windows, 1) && i < 64; i++) {
            // (first what's open in it: tables, groups, ids, colours - ImGui knows how it was as it began)
            ImGuiP.ErrorCheckEndWindowRecover(null!);
            if((ui.CurrentWindow.Flags & ImGuiWindowFlags.ChildWindow) != 0) ImGui.EndChild(); else ImGui.End();
        }
        if(ui.ColorStack.Size > was.Colours) ImGui.PopStyleColor(ui.ColorStack.Size - was.Colours);
        if(ui.StyleVarStack.Size > was.Vars) ImGui.PopStyleVar(ui.StyleVarStack.Size - was.Vars);
        for(var i = 0; !ui.CurrentWindow.IsNull && ui.CurrentWindow.IDStack.Size > was.Ids && i < 64; i++) ImGui.PopID();
        return true;
    }

    /// <summary>(As a frame begins, nothing drawn yet) an icon font still on from before - one without letters, whichever: nobody has one on there. Off with it.</summary>
    internal static void Leftover() {
        var ui = ImGui.GetCurrentContext();
        if(ui.IsNull || ui.CurrentWindowStack.Size > 1) return;
        for(var i = 0; ui.FontStack.Size > 0 && ui.FontStack[ui.FontStack.Size - 1] is { IsNull: false } last && last.FindGlyphNoFallback('a') == null && i < 64; i++) ImGui.PopFont();
    }
}

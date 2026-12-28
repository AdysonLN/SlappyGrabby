using System;
using System.Collections.Generic;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;

namespace GrabbySlappy.Tests;

/// <summary>A name plate as Dalamud hands it on: its texts stay as they were written, as the game's do.</summary>
internal sealed unsafe class Plate(IGameObject? who, string name, string title = "", string prefix = "", bool over = true) : INamePlateUpdateHandler {
    private readonly Dictionary<NamePlateStringField, byte[]> texts = new() {
        [NamePlateStringField.Name] = Encoding.UTF8.GetBytes(name), [NamePlateStringField.Title] = Encoding.UTF8.GetBytes(title), [NamePlateStringField.StatusPrefix] = Encoding.UTF8.GetBytes(prefix),
    };
    public int Writes, Asked;
    public bool Breaks;

    /// <summary>A text of it, with "|" for the game's line break.</summary>
    public string this[NamePlateStringField field] => Encoding.UTF8.GetString(texts[field]).Replace("\u0002\u0010\u0001\u0003", "|");
    public string All => $"{this[NamePlateStringField.Title]}/{this[NamePlateStringField.StatusPrefix]}/{this[NamePlateStringField.Name]}";

    public IGameObject? GameObject { get { Asked++; return who; } }
    public bool IsPrefixTitle { get; set; } = over;
    public bool DisplayTitle { get; set; } = title.Length > 0;
    public ReadOnlySpan<byte> GetFieldAsSpan(NamePlateStringField field) => Breaks ? throw new InvalidOperationException("broken") : texts[field];
    public void SetField(NamePlateStringField field, ReadOnlySpan<byte> value) {
        if(value.IndexOf((byte)0) != value.Length - 1) throw new ArgumentException("not ended with a 0, or cut short by one");
        texts[field] = value[..^1].ToArray();
        Writes++;
    }

    // ---- not asked for by a status
    private static NotSupportedException No => new();
    public ulong GameObjectId => throw No;
    public INamePlateInfoView InfoView => throw No;
    public int ArrayIndex => throw No;
    public IBattleChara? BattleChara => throw No;
    public IPlayerCharacter? PlayerCharacter => throw No;
    public nint NamePlateInfoAddress => throw No;
    public nint NamePlateObjectAddress => throw No;
    public NamePlateKind NamePlateKind => throw No;
    public int UpdateFlags => throw No;
    public uint TextColor { get => throw No; set => throw No; }
    public uint EdgeColor { get => throw No; set => throw No; }
    public int MarkerIconId { get => throw No; set => throw No; }
    public int NameIconId { get => throw No; set => throw No; }
    public int NamePlateIndex => throw No;
    public int DrawFlags => throw No;
    public int VisibilityFlags { get => throw No; set => throw No; }
    public bool IsUpdating => throw No;
    public SeString Name { get => throw No; set => throw No; }
    public NamePlateSimpleParts NameParts => throw No;
    public SeString Title { get => throw No; set => throw No; }
    public NamePlateQuotedParts TitleParts => throw No;
    public SeString FreeCompanyTag { get => throw No; set => throw No; }
    public NamePlateQuotedParts FreeCompanyTagParts => throw No;
    public SeString StatusPrefix { get => throw No; set => throw No; }
    public SeString TargetSuffix { get => throw No; set => throw No; }
    public SeString LevelPrefix { get => throw No; set => throw No; }
    public void RemoveName() => throw No;
    public void RemoveTitle() => throw No;
    public void RemoveFreeCompanyTag() => throw No;
    public void RemoveStatusPrefix() => throw No;
    public void RemoveTargetSuffix() => throw No;
    public void RemoveLevelPrefix() => throw No;
    public byte* GetFieldAsPointer(NamePlateStringField field) => throw No;
    public string GetFieldAsString(NamePlateStringField field) => throw No;
    public SeString GetFieldAsSeString(NamePlateStringField field) => throw No;
    public void SetField(NamePlateStringField field, string value) => throw No;
    public void SetField(NamePlateStringField field, SeString value) => throw No;
    public void SetField(NamePlateStringField field, byte* value) => throw No;
    public void RemoveField(NamePlateStringField field) => throw No;
}

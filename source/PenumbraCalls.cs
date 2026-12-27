namespace GrabbySlappy;

/// <summary>Penumbra asked something, by its name for it. What it throws - it isn't there, or not that version - is for whoever asked.</summary>
internal static class PenumbraCalls {
    internal static TRet PenumbraFunc<T1, T2, TRet>(string label, T1 a, T2 b) => Interface.GetIpcSubscriber<T1, T2, TRet>(label).InvokeFunc(a, b);
    internal static TRet PenumbraFunc<T1, T2, T3, TRet>(string label, T1 a, T2 b, T3 c) => Interface.GetIpcSubscriber<T1, T2, T3, TRet>(label).InvokeFunc(a, b, c);
    internal static TRet PenumbraFunc<T1, T2, T3, T4, TRet>(string label, T1 a, T2 b, T3 c, T4 d) => Interface.GetIpcSubscriber<T1, T2, T3, T4, TRet>(label).InvokeFunc(a, b, c, d);
    internal static TRet PenumbraFunc<T1, T2, T3, T4, T5, TRet>(string label, T1 a, T2 b, T3 c, T4 d, T5 e) => Interface.GetIpcSubscriber<T1, T2, T3, T4, T5, TRet>(label).InvokeFunc(a, b, c, d, e);
    internal static TRet PenumbraFunc<T1, TRet>(string label, T1 a) => Interface.GetIpcSubscriber<T1, TRet>(label).InvokeFunc(a);
}

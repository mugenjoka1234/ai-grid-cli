#if !NET5_0_OR_GREATER
// netstandard2.1 (graphical client 6's target) has no runtime type for init-only setters / records.
// This shim supplies the marker type the C#9 compiler emits a modreq against; it is never
// used at runtime. Standard workaround for records in a netstandard2.1 classlib.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
#endif

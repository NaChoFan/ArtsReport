using System.Runtime.InteropServices;

namespace ArtsReport.Export.Pdf;

/// <summary>现有HarfBuzzSharp 7.3子集ABI，均为C调用约定；句柄所有权由PdfFontSubsetter单一入口管理。</summary>
internal static class PdfFontSubsetNative
{
    private const string Library = "libHarfBuzzSharp";
    [DllImport(Library, EntryPoint = "hb_blob_create", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr BlobCreate(byte[] data, uint length, int memoryMode, IntPtr userData, IntPtr destroy);
    [DllImport(Library, EntryPoint = "hb_blob_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void BlobDestroy(IntPtr blob);
    [DllImport(Library, EntryPoint = "hb_face_create", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr FaceCreate(IntPtr blob, uint index);
    [DllImport(Library, EntryPoint = "hb_face_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void FaceDestroy(IntPtr face);
    [DllImport(Library, EntryPoint = "hb_subset_input_create_or_fail", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr InputCreate();
    [DllImport(Library, EntryPoint = "hb_subset_input_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void InputDestroy(IntPtr input);
    [DllImport(Library, EntryPoint = "hb_subset_input_set_flags", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SetFlags(IntPtr input, uint flags);
    [DllImport(Library, EntryPoint = "hb_subset_input_unicode_set", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr UnicodeSet(IntPtr input);
    [DllImport(Library, EntryPoint = "hb_subset_input_glyph_set", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr GlyphSet(IntPtr input);
    [DllImport(Library, EntryPoint = "hb_subset_input_set", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr InputSet(IntPtr input, uint kind);
    [DllImport(Library, EntryPoint = "hb_set_add", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SetAdd(IntPtr set, uint value);
    [DllImport(Library, EntryPoint = "hb_set_del", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SetDelete(IntPtr set, uint value);
    [DllImport(Library, EntryPoint = "hb_subset_or_fail", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr Subset(IntPtr face, IntPtr input);
    [DllImport(Library, EntryPoint = "hb_face_reference_blob", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr FaceBlob(IntPtr face);
    [DllImport(Library, EntryPoint = "hb_blob_get_data", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr BlobData(IntPtr blob, out uint length);
}

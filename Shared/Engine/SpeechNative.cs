using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AegiNext.Mobile.Engine;

internal static unsafe partial class SpeechNative
{
    private const string LIBRARY = "aeginext_speech";

    [LibraryImport(LIBRARY, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint an_whisper_open(string path, int gpu);
    [LibraryImport(LIBRARY)]
    internal static partial void an_whisper_close(nint context);
    [LibraryImport(LIBRARY)]
    internal static partial int an_multilingual(nint context);
    [LibraryImport(LIBRARY, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int an_transcribe(nint context, float* samples, int count, string language, nint state,
        delegate* unmanaged[Cdecl]<nint, int, int, int> progress,
        delegate* unmanaged[Cdecl]<nint, long, long, nint, void> segment);
    [LibraryImport(LIBRARY, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint an_encoder_open(string model);
    [LibraryImport(LIBRARY)]
    internal static partial void an_encoder_close(nint encoder);
    [LibraryImport(LIBRARY)]
    internal static partial int an_embed(nint encoder, float* samples, int count, float* output);
    [LibraryImport(LIBRARY, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint an_diarizer_open(string segmentation, string embedding);
    [LibraryImport(LIBRARY)]
    internal static partial void an_diarizer_close(nint diarizer);
    [LibraryImport(LIBRARY)]
    internal static partial int an_segment(nint diarizer, float* samples, int count, nint state,
        delegate* unmanaged[Cdecl]<nint, int, int, int> progress,
        delegate* unmanaged[Cdecl]<nint, int, float, float, float, void> segment);
    [LibraryImport(LIBRARY, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint an_vox_open(string enroll, string chunk);
    [LibraryImport(LIBRARY)]
    internal static partial void an_vox_close(nint denoiser);
    [LibraryImport(LIBRARY)]
    internal static partial int an_enroll(nint denoiser, float* samples, int count);
    [LibraryImport(LIBRARY)]
    internal static partial int an_isolate(nint denoiser, float* samples, int count, float* output);
}

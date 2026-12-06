using Android.Content;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioTrackHeightPreferences : Java.Lang.Object, ISharedPreferencesOnSharedPreferenceChangeListener
{
    internal const int MINIMUM_HEIGHT = 32;
    internal const int MAXIMUM_HEIGHT = 240;
    private const string WAVEFORM_KEY = "waveform-height";
    private const string SPECTROGRAM_KEY = "spectrogram-height";
    private const int DEFAULT_WAVEFORM_HEIGHT = 44;
    private const int DEFAULT_SPECTROGRAM_HEIGHT = 68;
    private readonly ISharedPreferences preferences;
    private int waveform;
    private int spectrogram;

    internal AudioTrackHeightPreferences(Context context)
    {
        preferences = context.GetSharedPreferences("timeline-audio-tracks", FileCreationMode.Private)!;
        waveform = Read(WAVEFORM_KEY, DEFAULT_WAVEFORM_HEIGHT);
        spectrogram = Read(SPECTROGRAM_KEY, DEFAULT_SPECTROGRAM_HEIGHT);
        preferences.RegisterOnSharedPreferenceChangeListener(this);
    }

    internal event Action? Changed;

    internal int Get(AudioTrackKind kind) => kind == AudioTrackKind.WAVEFORM ? waveform : spectrogram;

    internal void Set(AudioTrackKind kind, int value)
    {
        value = Clamp(value);
        if (value == Get(kind))
        {
            return;
        }
        var key = kind == AudioTrackKind.WAVEFORM ? WAVEFORM_KEY : SPECTROGRAM_KEY;
        using var editor = preferences.Edit()!;
        editor.PutInt(key, value);
        editor.Apply();
    }

    internal static int Clamp(int value) => Math.Clamp(value, MINIMUM_HEIGHT, MAXIMUM_HEIGHT);

    internal static string HeightLabel(AudioTrackKind kind) => kind == AudioTrackKind.WAVEFORM ? "波形轨道高度" : "语谱轨道高度";

    public void OnSharedPreferenceChanged(ISharedPreferences? sharedPreferences, string? key)
    {
        var nextWaveform = Read(WAVEFORM_KEY, DEFAULT_WAVEFORM_HEIGHT);
        var nextSpectrogram = Read(SPECTROGRAM_KEY, DEFAULT_SPECTROGRAM_HEIGHT);
        if (waveform == nextWaveform && spectrogram == nextSpectrogram)
        {
            return;
        }
        waveform = nextWaveform;
        spectrogram = nextSpectrogram;
        Changed?.Invoke();
    }

    private int Read(string key, int fallback) => Clamp(preferences.GetInt(key, fallback));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            preferences.UnregisterOnSharedPreferenceChangeListener(this);
        }
        base.Dispose(disposing);
    }
}

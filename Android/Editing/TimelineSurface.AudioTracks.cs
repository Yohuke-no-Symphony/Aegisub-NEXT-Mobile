using Android.Graphics;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class TimelineSurface
{
    private const float AUDIO_TRACK_GRIP_HIT_HEIGHT = 20;
    private const int AUDIO_TRACK_ACCESSIBILITY_STEP = 4;
    private static readonly AudioTrackKind[] audioTrackOrder = [AudioTrackKind.SPECTROGRAM, AudioTrackKind.WAVEFORM];
    private (AudioTrackKind Kind, int Pointer, float Y, float VerticalOffset, int InitialHeight, int Height)? audioTrackResize;
    private bool ownsAudioTrackResize;

    private int AudioTrackHeight(AudioTrackKind kind) => audioTrackResize is { } draft && draft.Kind == kind
        ? draft.Height : screen.AudioTrackHeights.Get(kind);

    private bool IsAudioTrackVisible(AudioTrackKind kind) => kind == AudioTrackKind.WAVEFORM
        ? Show("TimelineWaveformVisible", true) : Show("TimelineSpectrumVisible", false);

    private (float Top, float Bottom) AudioTrackBand(AudioTrackKind kind)
    {
        var top = Ruler - verticalOffset;
        return kind == AudioTrackKind.SPECTROGRAM ? (top, top + SpectrumHeight) : (top + SpectrumHeight, top + AudioHeight);
    }

    private void DrawAudioTrackHeader(Canvas canvas, AudioTrackKind kind)
    {
        var (top, bottom) = AudioTrackBand(kind);
        if (bottom <= top || bottom <= Ruler || top >= Height)
        {
            return;
        }

        var title = kind == AudioTrackKind.SPECTROGRAM ? "语谱" : "波形";
        Text(canvas, Ui.L(title), Ui.Unit(8), top + Ui.Unit(17), Ui.Secondary, 11);
        Rect(canvas, 0, bottom - 1, Header, bottom, Ui.Line);
        if (bottom > Height)
        {
            return;
        }
        var gripHalfWidth = Ui.Unit(12);
        var gripY = bottom - Ui.Unit(6);
        var gripColor = audioTrackResize?.Kind == kind ? Ui.Foreground : Ui.Secondary;
        Rect(canvas, Header / 2 - gripHalfWidth, gripY, Header / 2 + gripHalfWidth, gripY + Ui.Unit(2), gripColor);
    }

    private AudioTrackKind? AudioTrackResizeTarget(float x, float y)
    {
        if (x < 0 || x >= Header || y < Ruler || y >= Height)
        {
            return null;
        }
        foreach (var kind in audioTrackOrder)
        {
            var (top, bottom) = AudioTrackBand(kind);
            if (bottom <= Height && y >= Math.Max(top, bottom - Ui.Unit(AUDIO_TRACK_GRIP_HIT_HEIGHT)) && y < bottom)
            {
                return kind;
            }
        }
        return null;
    }

    private bool HandleAudioTrackResize(MotionEvent e)
    {
        if (e.ActionMasked == MotionEventActions.Down)
        {
            ResetAudioTrackResize();
            if ((e.ButtonState & MotionEventButtonState.Secondary) != 0 || AudioTrackResizeTarget(e.GetX(), e.GetY()) is not { } kind)
            {
                return false;
            }
            var height = AudioTrackHeight(kind);
            audioTrackResize = (kind, e.GetPointerId(0), e.GetY(), verticalOffset, height, height);
            ownsAudioTrackResize = true;
            RequestFocus();
            Parent?.RequestDisallowInterceptTouchEvent(true);
            DelayPlaybackFollow();
            Invalidate();
            return true;
        }

        if (!ownsAudioTrackResize)
        {
            return false;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.Move:
                PreviewAudioTrackResize(e);
                break;
            case MotionEventActions.PointerDown:
                FinishAudioTrackResize(false);
                break;
            case MotionEventActions.Up:
                PreviewAudioTrackResize(e);
                FinishAudioTrackResize(true);
                ResetAudioTrackResize();
                break;
            case MotionEventActions.Cancel:
                ResetAudioTrackResize();
                break;
        }
        return true;
    }

    private void PreviewAudioTrackResize(MotionEvent e)
    {
        if (audioTrackResize is not { } draft)
        {
            return;
        }
        var pointer = e.FindPointerIndex(draft.Pointer);
        if (pointer < 0)
        {
            FinishAudioTrackResize(false);
            return;
        }
        var density = Ui.Activity.Resources!.DisplayMetrics!.Density;
        var delta = (int)Math.Round((e.GetY(pointer) - draft.Y) / density);
        var next = AudioTrackHeightPreferences.Clamp(draft.InitialHeight + delta);
        if (next == draft.Height)
        {
            return;
        }
        draft.Height = next;
        audioTrackResize = draft;
        verticalOffset = draft.VerticalOffset;
        DelayPlaybackFollow();
        RefreshAudioTrackLayout();
    }

    private void FinishAudioTrackResize(bool commit)
    {
        if (audioTrackResize is not { } draft)
        {
            return;
        }
        audioTrackResize = null;
        verticalOffset = draft.VerticalOffset;
        if (commit && draft.Height != draft.InitialHeight)
        {
            screen.AudioTrackHeights.Set(draft.Kind, draft.Height);
        }
        RefreshAudioTrackLayout();
    }

    private void ResetAudioTrackResize()
    {
        if (ownsAudioTrackResize)
        {
            ownsAudioTrackResize = false;
            FinishAudioTrackResize(false);
            Parent?.RequestDisallowInterceptTouchEvent(false);
        }
    }

    private void OnAudioTrackHeightsChanged()
    {
        if (audioTrackResize.HasValue)
        {
            FinishAudioTrackResize(false);
        }
        else
        {
            RefreshAudioTrackLayout();
        }
    }

    private void RefreshAudioTrackLayout()
    {
        verticalOffset = Math.Clamp(verticalOffset, 0, MaximumVertical);
        accessibility.InvalidateRoot();
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        ResetAudioTrackResize();
        lastDownTime = -1;
        EndRangeGesture();
        pressed = marker = null;
        moved = hadPinch = false;
        base.OnDetachedFromWindow();
    }
}

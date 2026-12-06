using Android.Media;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class PreparedMediaListener(Action<MediaPlayer?> prepared) : Java.Lang.Object, MediaPlayer.IOnPreparedListener
{
    public void OnPrepared(MediaPlayer? player) => prepared(player);
}

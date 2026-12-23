using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SpeechCandidateAdapter(SpeechCandidate[] items, Func<SpeechCandidate, View> create) : BaseAdapter<SpeechCandidate>
{
    public override int Count => items.Length;
    public override SpeechCandidate this[int position] => items[position];
    public override long GetItemId(int position) => position;
    public override View GetView(int position, View? convertView, ViewGroup? parent) => create(items[position]);
}

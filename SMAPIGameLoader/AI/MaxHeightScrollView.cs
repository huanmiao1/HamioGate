using Android.Content;
using Android.Views;
using Android.Widget;

namespace SMAPIGameLoader.Ai
{
    // ScrollView that wraps content normally but never exceeds MaxHeightPx,
    // so fixed dialog bottom bars stay visible in landscape and small windows.
    internal sealed class MaxHeightScrollView : ScrollView
    {
        public int MaxHeightPx { get; set; } = 100000;

        public MaxHeightScrollView(Context context) : base(context)
        {
            VerticalScrollBarEnabled = false;
            OverScrollMode = OverScrollMode.Never;
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            if (MaxHeightPx > 0)
                heightMeasureSpec = MeasureSpec.MakeMeasureSpec(MaxHeightPx, MeasureSpecMode.AtMost);
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }
    }
}

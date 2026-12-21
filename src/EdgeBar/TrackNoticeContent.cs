using System.Windows.Media.Imaging;

namespace EdgeBar;

internal sealed record TrackNoticeContent(string Title, string Artist, BitmapSource? Cover);

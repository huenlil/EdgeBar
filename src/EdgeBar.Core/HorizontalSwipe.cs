namespace EdgeBar.Core;

public sealed class HorizontalSwipe
{
    public const int Threshold = 120;
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Touching = TimeSpan.FromMilliseconds(9), Coasting = TimeSpan.FromMilliseconds(13);
    private int _rest, _back, _backParts, _acted, _slow, _quick;
    private bool _spent, _coasting;
    private DateTimeOffset _last = DateTimeOffset.MinValue, _vertical = DateTimeOffset.MinValue;

    public void Vertical(DateTimeOffset now) => _vertical = now;

    public int Feed(int delta, DateTimeOffset now)
    {
        var gap = now - _last;
        if (gap >= Quiet) { _rest = 0; _acted = 0; _spent = false; Restart(); }
        _last = now;
        if (now - _vertical < Quiet) { _spent = true; _acted = 0; }
        if (delta == 0) return 0;
        if (_spent)
        {
            if (_acted == 0) return 0;
            if (Math.Sign(delta) == _acted)
            {
                _back = 0; _backParts = 0;
                _slow = gap >= Coasting ? _slow + 1 : 0;
                _quick = gap <= Touching ? _quick + 1 : 0;
                if (_slow >= 2) _coasting = true;
                if (!_coasting || _quick < 3) return 0;
                Restart();
                return _acted;
            }
            _back += delta; _backParts++;
            if (_backParts < 2 || Math.Abs(_back) < Threshold) return 0;
            _acted = -_acted; Restart();
            return _acted;
        }
        if (Math.Sign(delta) != Math.Sign(_rest)) _rest = 0;
        _rest += delta;
        if (Math.Abs(_rest) < Threshold) return 0;
        int direction = Math.Sign(_rest);
        _rest = 0; _spent = true; _acted = direction; Restart();
        return direction;
    }

    private void Restart() { _back = 0; _backParts = 0; _slow = 0; _quick = 0; _coasting = false; }
}

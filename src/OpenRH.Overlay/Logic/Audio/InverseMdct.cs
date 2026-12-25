namespace OpenRH.Overlay.Logic.Audio;

/// <summary>Turns a spectrum of size/2 values into a block of size samples, by way of a Fourier transform of size/4.</summary>
internal sealed class InverseMdct
{
    private readonly int _size;
    private readonly int _quarter;
    private readonly float[] _twistCos;
    private readonly float[] _twistSin;
    private readonly float[] _cos;
    private readonly float[] _sin;
    private readonly int[] _order;
    private readonly float[] _re;
    private readonly float[] _im;

    public InverseMdct(int size)
    {
        _size = size;
        _quarter = size / 4;
        _re = new float[_quarter];
        _im = new float[_quarter];
        _twistCos = new float[_quarter];
        _twistSin = new float[_quarter];
        _cos = new float[_quarter / 2];
        _sin = new float[_quarter / 2];
        _order = new int[_quarter];
        for (var i = 0; i < _quarter; i++)
        {
            var angle = 2 * Math.PI * (i + 0.125) / size;
            (_twistCos[i], _twistSin[i]) = ((float)Math.Cos(angle), (float)Math.Sin(angle));
            _order[i] = i == 0 ? 0 : (_order[i >> 1] >> 1) | ((i & 1) * (_quarter / 2));
        }

        for (var i = 0; i < _quarter / 2; i++)
        {
            var angle = 2 * Math.PI * i / _quarter;
            (_cos[i], _sin[i]) = ((float)Math.Cos(angle), (float)Math.Sin(angle));
        }
    }

    public void Run(float[] spectrum, float[] block)
    {
        var half = _size / 2;
        for (var i = 0; i < _quarter; i++)
        {
            var (re, im) = (spectrum[half - 1 - (2 * i)], spectrum[2 * i]);
            var to = _order[i];
            _re[to] = (re * _twistCos[i]) - (im * _twistSin[i]);
            _im[to] = (re * _twistSin[i]) + (im * _twistCos[i]);
        }

        Transform();

        // The middle half of the block holds everything; the outer quarters mirror it.
        for (var i = 0; i < _quarter; i++)
        {
            var even = (_re[i] * _twistCos[i]) - (_im[i] * _twistSin[i]);
            var other = _quarter - 1 - i;
            var odd = -(_re[other] * _twistSin[other]) - (_im[other] * _twistCos[other]);
            block[_quarter + (2 * i)] = even;
            block[_quarter + (2 * i) + 1] = odd;
        }

        for (var i = 0; i < _quarter; i++)
        {
            block[i] = -block[half - 1 - i];
            block[_size - 1 - i] = block[half + i];
        }
    }

    private void Transform()
    {
        for (var length = 2; length <= _quarter; length *= 2)
        {
            var half = length / 2;
            var stride = _quarter / length;
            for (var start = 0; start < _quarter; start += length)
            {
                for (var i = 0; i < half; i++)
                {
                    var (cos, sin) = (_cos[i * stride], _sin[i * stride]);
                    var (a, b) = (start + i, start + i + half);
                    var re = (_re[b] * cos) - (_im[b] * sin);
                    var im = (_re[b] * sin) + (_im[b] * cos);
                    (_re[b], _im[b]) = (_re[a] - re, _im[a] - im);
                    (_re[a], _im[a]) = (_re[a] + re, _im[a] + im);
                }
            }
        }
    }
}

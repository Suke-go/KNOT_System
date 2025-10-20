using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tracks heart rate using short-term counts and long-term EMA smoothing.
/// Maintains simple variability metrics based on RR intervals.
/// </summary>
public class HeartRateTracker : MonoBehaviour
{
    [SerializeField] private float shortTermWindowSeconds = 5f;
    [SerializeField] private float emaTimeConstantSeconds = 180f;
    [SerializeField] private DataLogger dataLogger;

    private readonly List<double> _beatTimes = new List<double>();
    private double _lastBeatTime = double.NaN;
    private double _lastEmaUpdateTime = double.NaN;
    private float _emaBpm;
    private bool _emaInitialized;
    private float _rrMean;
    private float _rrSqMean;

    public float ShortTermBpm { get; private set; }
    public float EmaBpm => _emaBpm;
    public float RrVariance { get; private set; }

    public event Action<float, float, float> OnHeartRateUpdated;

    public void RegisterBeat(double timeSeconds)
    {
        if (double.IsNaN(timeSeconds))
        {
            return;
        }

        _beatTimes.Add(timeSeconds);
        PruneOldBeats(timeSeconds);
        UpdateShortTermBpm();
        UpdateEma(timeSeconds);
        UpdateVariability(timeSeconds);

        OnHeartRateUpdated?.Invoke(ShortTermBpm, _emaBpm, RrVariance);
        dataLogger?.AppendBpm(timeSeconds, ShortTermBpm, _emaBpm);
    }

    private void PruneOldBeats(double timeSeconds)
    {
        var threshold = timeSeconds - shortTermWindowSeconds;
        while (_beatTimes.Count > 0 && _beatTimes[0] < threshold)
        {
            _beatTimes.RemoveAt(0);
        }
    }

    private void UpdateShortTermBpm()
    {
        if (_beatTimes.Count < 2)
        {
            ShortTermBpm = 0f;
            return;
        }

        ShortTermBpm = (float)(_beatTimes.Count / shortTermWindowSeconds * 60.0);
    }

    private void UpdateEma(double timeSeconds)
    {
        var tau = Mathf.Max(emaTimeConstantSeconds, 1f);
        if (!_emaInitialized)
        {
            _emaBpm = ShortTermBpm;
            _emaInitialized = true;
            _lastEmaUpdateTime = timeSeconds;
            return;
        }

        var delta = (float)(timeSeconds - _lastEmaUpdateTime);
        if (delta <= 0f)
        {
            return;
        }

        var alpha = 1f - Mathf.Exp(-delta / tau);
        _emaBpm = Mathf.Lerp(_emaBpm, ShortTermBpm, alpha);
        _lastEmaUpdateTime = timeSeconds;
    }

    private void UpdateVariability(double timeSeconds)
    {
        if (double.IsNaN(_lastBeatTime))
        {
            _lastBeatTime = timeSeconds;
            RrVariance = 0f;
            return;
        }

        var rr = (float)(timeSeconds - _lastBeatTime);
        _lastBeatTime = timeSeconds;

        var alpha = 0.1f;
        _rrMean = Mathf.Lerp(_rrMean, rr, alpha);
        _rrSqMean = Mathf.Lerp(_rrSqMean, rr * rr, alpha);
        RrVariance = Mathf.Max(0f, _rrSqMean - _rrMean * _rrMean);
    }
}

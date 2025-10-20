using System;
using UnityEngine;

/// <summary>
/// Detects S1/S2 heart sound pairs using an adaptive envelope threshold.
/// Emits a beat event when a valid pair is found within the pairing window.
/// </summary>
public class BeatDetector : MonoBehaviour
{
    [SerializeField] private float thresholdScale = 1.6f;
    [SerializeField] private float minThreshold = 0.02f;
    [SerializeField] private float refractorySeconds = 0.25f;
    [SerializeField] private float pairingWindowSeconds = 0.15f;
    [SerializeField] private float baselineWindowSeconds = 2.5f;
    [SerializeField] private HeartRateTracker heartRateTracker;

    private double _lastBeatTime = double.NegativeInfinity;
    private float _baseline;
    private bool _baselineInitialized;
    private double _firstPeakTime = double.NaN;

    public event Action<double> OnBeat;

    public void ProcessFrame(float[] normalized, float[] envelope, double frameStartSample, float sampleRate)
    {
        if (envelope == null)
        {
            return;
        }

        var alpha = 1f - Mathf.Exp(-1f / Mathf.Max(1f, baselineWindowSeconds * sampleRate));

        for (int i = 0; i < envelope.Length; i++)
        {
            var env = envelope[i];
            var currentTime = (frameStartSample + i) / sampleRate;

            UpdateBaseline(env, alpha);
            var threshold = Mathf.Max(minThreshold, _baseline * thresholdScale);

            if (env > threshold)
            {
                HandlePeak(currentTime, env);
            }

            if (!double.IsNaN(_firstPeakTime) && currentTime - _firstPeakTime > pairingWindowSeconds)
            {
                RegisterBeat(_firstPeakTime);
                ResetPeakState();
            }

        }
    }

    private void UpdateBaseline(float value, float alpha)
    {
        if (!_baselineInitialized)
        {
            _baseline = value;
            _baselineInitialized = true;
        }
        else
        {
            _baseline += alpha * (value - _baseline);
        }
    }

    private void HandlePeak(double time, float value)
    {
        if (time - _lastBeatTime < refractorySeconds)
        {
            return;
        }

        if (double.IsNaN(_firstPeakTime))
        {
            _firstPeakTime = time;
        }
        else if (time - _firstPeakTime <= pairingWindowSeconds)
        {
            var beatTime = (_firstPeakTime + time) * 0.5;
            RegisterBeat(beatTime);
            ResetPeakState();
        }
        else
        {
            RegisterBeat(time);
            ResetPeakState();
        }
    }

    private void RegisterBeat(double time)
    {
        _lastBeatTime = time;
        OnBeat?.Invoke(time);
        heartRateTracker?.RegisterBeat(time);
    }

    private void ResetPeakState()
    {
        _firstPeakTime = double.NaN;
    }
}

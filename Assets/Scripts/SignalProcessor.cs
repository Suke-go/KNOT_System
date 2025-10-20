using System;
using UnityEngine;

/// <summary>
/// Applies band-pass filtering, normalization, envelope extraction, and sample-hold smoothing.
/// Delegates beat detection so we can adjust filter parameters independently.
/// </summary>
public class SignalProcessor : MonoBehaviour
{
    [SerializeField] private float highPassCutoff = 20f;
    [SerializeField] private float lowPassCutoff = 200f;
    [SerializeField] private float sampleHoldIntervalMs = 10f;
    [SerializeField] private BeatDetector beatDetector;
    [SerializeField] private bool logDebugStats;

    private BiquadFilter _highPass;
    private BiquadFilter _lowPass;
    private EnvelopeFollower _envelope;
    private RollingStats _stats;
    private float _sampleRate = 48000f;
    private int _holdSamples;
    private int _holdCounter;
    private float _heldValue;
    private bool _initialized;
    private double _processedSamples;

    public event Action<float> OnSampleHoldValue;

    private void Awake()
    {
        var detectedSampleRate = AudioSettings.outputSampleRate;
        if (detectedSampleRate <= 0)
        {
            detectedSampleRate = Mathf.RoundToInt(_sampleRate);
        }

        Configure(detectedSampleRate);
    }

    public void Configure(float sampleRate)
    {
        _sampleRate = Mathf.Max(1f, sampleRate);
        _highPass = BiquadFilter.CreateHighPass(_sampleRate, highPassCutoff, 1f);
        _lowPass = BiquadFilter.CreateLowPass(_sampleRate, lowPassCutoff, 0.707f);
        _envelope = new EnvelopeFollower(_sampleRate, 8f);
        _stats = new RollingStats(Mathf.RoundToInt(_sampleRate));
        _holdSamples = Mathf.Max(1, Mathf.RoundToInt(sampleHoldIntervalMs / 1000f * _sampleRate));
        _holdCounter = 0;
        _heldValue = 0f;
        _processedSamples = 0d;
        _initialized = true;
    }

    public void SubmitFrame(float[] frame, double frameStartSample)
    {
        if (!_initialized)
        {
            Debug.LogWarning("SignalProcessor was not configured before use. Calling Configure with default rate.");
            Configure(_sampleRate);
        }

        if (frame == null)
        {
            return;
        }

        var normalized = new float[frame.Length];
        var envelope = new float[frame.Length];

        for (int i = 0; i < frame.Length; i++)
        {
            var sample = frame[i];

            sample = _highPass.Process(sample);
            sample = _lowPass.Process(sample);

            _stats.Push(sample);
            var std = _stats.StandardDeviation;
            var mean = _stats.Mean;
            var normalizedSample = std > 1e-5f ? (sample - mean) / std : 0f;
            normalized[i] = normalizedSample;

            var env = _envelope.Process(Mathf.Abs(normalizedSample));
            envelope[i] = env;

            _holdCounter++;
            if (_holdCounter >= _holdSamples)
            {
                _heldValue = env;
                _holdCounter = 0;
                OnSampleHoldValue?.Invoke(_heldValue);
            }
        }

        _processedSamples = frameStartSample + frame.Length;
        beatDetector?.ProcessFrame(normalized, envelope, frameStartSample, _sampleRate);

        if (logDebugStats && frame.Length > 0)
        {
            Debug.Log($"SignalProcessor avg env: {Mathf.Max(0.0001f, envelope[frame.Length - 1])}");
        }
    }

    private void OnValidate()
    {
        if (_initialized)
        {
            Configure(_sampleRate);
        }
    }

    private class EnvelopeFollower
    {
        private readonly float _alpha;
        private float _value;

        public EnvelopeFollower(float sampleRate, float cutoffHz)
        {
            var rc = 1f / (2f * Mathf.PI * Mathf.Max(0.001f, cutoffHz));
            var dt = 1f / Mathf.Max(1f, sampleRate);
            _alpha = dt / (rc + dt);
        }

        public float Process(float input)
        {
            _value += _alpha * (input - _value);
            return _value;
        }
    }

    private class RollingStats
    {
        private readonly float[] _buffer;
        private int _index;
        private int _count;
        private double _sum;
        private double _sumSq;

        public RollingStats(int windowSize)
        {
            _buffer = new float[Mathf.Max(1, windowSize)];
        }

        public float Mean => _count == 0 ? 0f : (float)(_sum / _count);
        public float StandardDeviation
        {
            get
            {
                if (_count == 0)
                {
                    return 0f;
                }

                var mean = _sum / _count;
                var variance = Math.Max(0.0, (_sumSq / _count) - mean * mean);
                return (float)Math.Sqrt(variance);
            }
        }

        public void Push(float sample)
        {
            var removed = _buffer[_index];

            _buffer[_index] = sample;
            _index = (_index + 1) % _buffer.Length;

            if (_count < _buffer.Length)
            {
                _count++;
            }

            _sum += sample - removed;
            _sumSq += sample * sample - removed * removed;
        }
    }

    private class BiquadFilter
    {
        private readonly float _a0;
        private readonly float _a1;
        private readonly float _a2;
        private readonly float _b1;
        private readonly float _b2;
        private float _z1;
        private float _z2;

        private BiquadFilter(float a0, float a1, float a2, float b1, float b2)
        {
            _a0 = a0;
            _a1 = a1;
            _a2 = a2;
            _b1 = b1;
            _b2 = b2;
        }

        public float Process(float input)
        {
            var result = _a0 * input + _z1;
            _z1 = _a1 * input + _z2 - _b1 * result;
            _z2 = _a2 * input - _b2 * result;
            return result;
        }

        public static BiquadFilter CreateHighPass(float sampleRate, float cutoff, float q)
        {
            cutoff = Mathf.Max(1f, cutoff);
            var omega = 2f * Mathf.PI * cutoff / sampleRate;
            var alpha = Mathf.Sin(omega) / (2f * q);
            var cos = Mathf.Cos(omega);

            var b0 = (1f + cos) / 2f;
            var b1 = -(1f + cos);
            var b2 = (1f + cos) / 2f;
            var a0 = 1f + alpha;
            var a1 = -2f * cos;
            var a2 = 1f - alpha;

            return new BiquadFilter(b0 / a0, b1 / a0, b2 / a0, -a1 / a0, -a2 / a0);
        }

        public static BiquadFilter CreateLowPass(float sampleRate, float cutoff, float q)
        {
            cutoff = Mathf.Max(1f, cutoff);
            var omega = 2f * Mathf.PI * cutoff / sampleRate;
            var alpha = Mathf.Sin(omega) / (2f * q);
            var cos = Mathf.Cos(omega);

            var b0 = (1f - cos) / 2f;
            var b1 = 1f - cos;
            var b2 = (1f - cos) / 2f;
            var a0 = 1f + alpha;
            var a1 = -2f * cos;
            var a2 = 1f - alpha;

            return new BiquadFilter(b0 / a0, b1 / a0, b2 / a0, -a1 / a0, -a2 / a0);
        }
    }
}

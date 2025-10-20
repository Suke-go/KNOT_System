using System;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// Splits stereo audio frames into per-participant buffers and forwards them to processors.
/// Keeps channel swap and mute logic in one place so UI bindings stay simple.
/// </summary>
[RequireComponent(typeof(AudioListener))]
public class InputRouter : MonoBehaviour
{
    [SerializeField] private SignalProcessor processorA;
    [SerializeField] private SignalProcessor processorB;
    [SerializeField] private DataLogger dataLogger;
    [SerializeField] private bool swapChannels;
    [SerializeField] private bool muteA;
    [SerializeField] private bool muteB;
    [SerializeField] private float analysisWindowSeconds = 10f;
    [SerializeField] private AudioSource speakerOutput;
    [SerializeField] private AudioSource tactileOutput;
    [SerializeField] private AudioMixerGroup speakerMixerGroup;
    [SerializeField] private AudioMixerGroup tactileMixerGroup;
    [SerializeField] [Range(-80f, 12f)] private float speakerGainDb = 0f;
    [SerializeField] [Range(-80f, 12f)] private float tactileGainDb = -6f;

    private float[] _bufferA;
    private float[] _bufferB;
    private int _bufferIndex;
    private int _bufferLength;
    private double _processedSamples;
    private readonly object _lock = new object();
    private float[] _ringA;
    private float[] _ringB;
    private int _ringCapacity;
    private int _ringWriteIndex;
    private int _ringSampleCount;
    private int _sampleRate = 44100;
    private readonly object _ringLock = new object();

    private void Awake()
    {
        int dspBufferSize;
        int dspBufferCount;
        AudioSettings.GetDSPBufferSize(out dspBufferSize, out dspBufferCount);
        _bufferLength = dspBufferSize;
        _bufferA = new float[_bufferLength];
        _bufferB = new float[_bufferLength];
        RebuildRingBuffers();
        ApplyMixerGroups();
        ApplyOutputGains();
    }

    public void ConfigureProcessors(SignalProcessor a, SignalProcessor b)
    {
        processorA = a;
        processorB = b;
    }

    public void ConfigureOutputs(AudioSource speaker, AudioSource tactile)
    {
        speakerOutput = speaker;
        tactileOutput = tactile;
        ApplyMixerGroups();
        ApplyOutputGains();
    }

    public void AssignMixerGroups(AudioMixerGroup speakerGroup, AudioMixerGroup tactileGroup)
    {
        speakerMixerGroup = speakerGroup;
        tactileMixerGroup = tactileGroup;
        ApplyMixerGroups();
    }

    public void SetSampleRate(int sampleRate)
    {
        _sampleRate = Mathf.Max(1, sampleRate);
        RebuildRingBuffers();
    }

    public void SetSwap(bool enable) => swapChannels = enable;
    public void SetMuteA(bool enable) => muteA = enable;
    public void SetMuteB(bool enable) => muteB = enable;
    public void SetSpeakerGainDb(float db)
    {
        speakerGainDb = Mathf.Clamp(db, -80f, 12f);
        ApplyOutputGains();
    }

    public void SetTactileGainDb(float db)
    {
        tactileGainDb = Mathf.Clamp(db, -80f, 12f);
        ApplyOutputGains();
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (channels < 2)
        {
            Debug.LogWarning($"InputRouter expects at least 2 channels, received {channels}.");
            return;
        }

        var samplesPerChannel = channels > 0 ? data.Length / channels : data.Length;
        EnsureBuffersInitialized(samplesPerChannel);

        for (int i = 0; i < data.Length; i += channels)
        {
            var left = data[i];
            var right = data[i + 1];

            if (swapChannels)
            {
                var temp = left;
                left = right;
                right = temp;
            }

            _bufferA[_bufferIndex] = muteA ? 0f : left;
            _bufferB[_bufferIndex] = muteB ? 0f : right;
            _bufferIndex++;

            if (_bufferIndex >= _bufferLength)
            {
                DispatchBuffers();
                _bufferIndex = 0;
            }
        }
    }

    private void DispatchBuffers()
    {
        var frameA = new float[_bufferLength];
        var frameB = new float[_bufferLength];

        Buffer.BlockCopy(_bufferA, 0, frameA, 0, sizeof(float) * _bufferLength);
        Buffer.BlockCopy(_bufferB, 0, frameB, 0, sizeof(float) * _bufferLength);
        AppendToRing(frameA, frameB);

        double frameStartSamples;
        lock (_lock)
        {
            frameStartSamples = _processedSamples;
            _processedSamples += _bufferLength;
        }

        processorA?.SubmitFrame(frameA, frameStartSamples);
        processorB?.SubmitFrame(frameB, frameStartSamples);
        dataLogger?.AppendAudioFrame(frameA, frameB);
    }

    private void RebuildRingBuffers()
    {
        var duration = Mathf.Max(1f, analysisWindowSeconds);
        lock (_ringLock)
        {
            _ringCapacity = Mathf.Max(1, Mathf.CeilToInt(_sampleRate * duration));
            _ringA = new float[_ringCapacity];
            _ringB = new float[_ringCapacity];
            _ringWriteIndex = 0;
            _ringSampleCount = 0;
        }
    }

    private void AppendToRing(float[] frameA, float[] frameB)
    {
        if (_ringA == null || _ringB == null)
        {
            return;
        }

        lock (_ringLock)
        {
            for (int i = 0; i < frameA.Length; i++)
            {
                _ringA[_ringWriteIndex] = frameA[i];
                _ringB[_ringWriteIndex] = frameB[i];
                _ringWriteIndex = (_ringWriteIndex + 1) % _ringCapacity;
                if (_ringSampleCount < _ringCapacity)
                {
                    _ringSampleCount++;
                }
            }
        }
    }

    public int CopyRecentSamples(float[] destination, bool channelA)
    {
        if (destination == null || _ringA == null || _ringB == null)
        {
            return 0;
        }

        lock (_ringLock)
        {
            if (_ringSampleCount == 0)
            {
                return 0;
            }

            var count = Mathf.Min(destination.Length, _ringSampleCount);
            var start = (_ringWriteIndex - count + _ringCapacity) % _ringCapacity;
            var source = channelA ? _ringA : _ringB;

            for (int i = 0; i < count; i++)
            {
                var idx = (start + i) % _ringCapacity;
                destination[i] = source[idx];
            }

            return count;
        }
    }

    private void ApplyMixerGroups()
    {
        if (speakerOutput != null)
        {
            speakerOutput.outputAudioMixerGroup = speakerMixerGroup;
        }

        if (tactileOutput != null)
        {
            tactileOutput.outputAudioMixerGroup = tactileMixerGroup;
        }
    }

    private void ApplyOutputGains()
    {
        if (speakerOutput != null)
        {
            speakerOutput.volume = DbToLinear(speakerGainDb);
        }

        if (tactileOutput != null)
        {
            tactileOutput.volume = DbToLinear(tactileGainDb);
        }
    }

    private static float DbToLinear(float db)
    {
        if (db <= -80f)
        {
            return 0f;
        }

        return Mathf.Pow(10f, db / 20f);
    }

    private void OnValidate()
    {
        analysisWindowSeconds = Mathf.Max(1f, analysisWindowSeconds);
        if (_ringCapacity > 0)
        {
            RebuildRingBuffers();
        }

        ApplyMixerGroups();
        ApplyOutputGains();
    }

    private void EnsureBuffersInitialized(int requiredSamplesPerChannel)
    {
        requiredSamplesPerChannel = Mathf.Max(1, requiredSamplesPerChannel);

        if (_bufferA != null && _bufferB != null &&
            _bufferA.Length == requiredSamplesPerChannel &&
            _bufferB.Length == requiredSamplesPerChannel)
        {
            return;
        }

        _bufferLength = requiredSamplesPerChannel;

        _bufferA = new float[_bufferLength];
        _bufferB = new float[_bufferLength];
    }
}

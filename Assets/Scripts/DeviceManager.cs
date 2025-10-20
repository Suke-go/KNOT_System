using System;
using UnityEngine;

/// <summary>
/// Handles microphone device selection and audio capture set up.
/// Keeps the device lifecycle separate so calibration can be triggered manually.
/// </summary>
public class DeviceManager : MonoBehaviour
{
    [SerializeField] private bool autoStart = true;
    [SerializeField] private int defaultSampleRate = 44100;
    [SerializeField] private int defaultBitDepth = 16;
    [SerializeField] private int bufferLengthSeconds = 15;
    [SerializeField] private AudioSource captureSource;
    [SerializeField] private SignalProcessor[] linkedProcessors;
    [SerializeField] private InputRouter inputRouter;
    [SerializeField] private DataLogger dataLogger;
    [SerializeField] private CapturePreset startupPreset = CapturePreset.Standard44116;

    public event Action<string, AudioClip, int, int> OnDeviceInitialized;
    public event Action OnDeviceStopped;

    private string _activeDevice;
    private AudioClip _captureClip;

    public string[] AvailableDevices => Microphone.devices;
    public string ActiveDevice => _activeDevice;
    public int ActiveSampleRate { get; private set; }
    public int ActiveBitDepth { get; private set; }

    private void Start()
    {
        ApplyCapturePreset(startupPreset);
        if (autoStart && AvailableDevices.Length > 0)
        {
            InitializeDevice(AvailableDevices[0], defaultSampleRate, defaultBitDepth);
        }
    }

    public void InitializeDevice(string deviceName, int sampleRate, int bitDepth)
    {
        if (string.IsNullOrEmpty(deviceName))
        {
            Debug.LogWarning("DeviceManager: deviceName is null or empty.");
            return;
        }

        TearDownDevice();

        ActiveBitDepth = bitDepth;
        ActiveSampleRate = sampleRate;
        _activeDevice = deviceName;

        _captureClip = Microphone.Start(deviceName, true, bufferLengthSeconds, sampleRate);
        if (captureSource != null)
        {
            captureSource.loop = true;
            captureSource.clip = _captureClip;
            captureSource.Play();
        }

        if (linkedProcessors != null)
        {
            foreach (var processor in linkedProcessors)
            {
                processor?.Configure(sampleRate);
            }
        }

        inputRouter?.SetSampleRate(sampleRate);
        dataLogger?.ConfigureSampleRate(sampleRate);

        OnDeviceInitialized?.Invoke(_activeDevice, _captureClip, ActiveSampleRate, ActiveBitDepth);
    }

    public void ApplyCaptureSettings(int sampleRate, int bitDepth)
    {
        defaultSampleRate = sampleRate;
        defaultBitDepth = bitDepth;

        if (!string.IsNullOrEmpty(_activeDevice))
        {
            var device = _activeDevice;
            InitializeDevice(device, sampleRate, bitDepth);
        }
    }

    public void ApplyCapturePreset(CapturePreset preset)
    {
        switch (preset)
        {
            case CapturePreset.Standard44116:
                ApplyCaptureSettings(44100, 16);
                break;
            case CapturePreset.High48024:
                ApplyCaptureSettings(48000, 24);
                break;
            default:
                ApplyCaptureSettings(defaultSampleRate, defaultBitDepth);
                break;
        }
    }

    public void UseStandardPreset()
    {
        ApplyCapturePreset(CapturePreset.Standard44116);
    }

    public void UseHighPreset()
    {
        ApplyCapturePreset(CapturePreset.High48024);
    }

    public void TearDownDevice()
    {
        if (!string.IsNullOrEmpty(_activeDevice) && Microphone.IsRecording(_activeDevice))
        {
            Microphone.End(_activeDevice);
        }

        if (captureSource != null && captureSource.isPlaying)
        {
            captureSource.Stop();
        }

        _captureClip = null;
        _activeDevice = null;
        OnDeviceStopped?.Invoke();
    }

    private void OnDestroy()
    {
        TearDownDevice();
    }

    public enum CapturePreset
    {
        Standard44116,
        High48024
    }
}

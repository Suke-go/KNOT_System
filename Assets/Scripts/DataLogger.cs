using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Buffers capture data per scene and writes WAV/CSV pairs after each scene ends.
/// Keeps I/O off the audio thread by queueing frames and flushing on the main thread.
/// </summary>
public class DataLogger : MonoBehaviour
{
    [SerializeField] private string rootFolderName = "Sessions";
    [SerializeField] private bool includeTimestampInFolder = true;

    private readonly ConcurrentQueue<float[]> _leftQueue = new ConcurrentQueue<float[]>();
    private readonly ConcurrentQueue<float[]> _rightQueue = new ConcurrentQueue<float[]>();

    private string _sessionFolder;
    private int _sampleRate;
    private SceneBuffer _activeScene;

    private class SceneBuffer
    {
        public string SceneId = "scene";
        public readonly List<float> LeftChannel = new List<float>(8192);
        public readonly List<float> RightChannel = new List<float>(8192);
        public readonly List<BpmEntry> BpmEntries = new List<BpmEntry>(256);
        public double LastLoggedTimestamp = double.NegativeInfinity;
        public BpmEntry LastSampledBpm;
        public bool HasLastSample;
    }

    private struct BpmEntry
    {
        public double Timestamp;
        public float ShortBpm;
        public float EmaBpm;
    }

    public bool HasActiveScene => _activeScene != null;

    public void ConfigureSampleRate(int sampleRate)
    {
        _sampleRate = Mathf.Max(1, sampleRate);
    }

    public void BeginSession(string sessionId, int sampleRate)
    {
        EndSession();

        ConfigureSampleRate(sampleRate);
        _sessionFolder = BuildSessionFolder(sessionId);
        Directory.CreateDirectory(_sessionFolder);
    }

    public void BeginScene(string sceneId)
    {
        FlushPendingFrames();

        if (_activeScene != null)
        {
            EndScene();
        }

        _activeScene = new SceneBuffer
        {
            SceneId = string.IsNullOrEmpty(sceneId) ? $"scene_{DateTime.Now:HHmmss}" : sceneId
        };
    }

    public void EndScene()
    {
        if (_activeScene == null)
        {
            return;
        }

        FlushPendingFrames();

        if (_activeScene.LeftChannel.Count > 0 && _activeScene.RightChannel.Count > 0)
        {
            WriteSceneAudio(_activeScene);
        }

        if (_activeScene.HasLastSample)
        {
            var entries = _activeScene.BpmEntries;
            var lastTimestamp = entries.Count > 0 ? entries[entries.Count - 1].Timestamp : double.NaN;
            if (entries.Count == 0 || Math.Abs(lastTimestamp - _activeScene.LastSampledBpm.Timestamp) > 0.001)
            {
                entries.Add(_activeScene.LastSampledBpm);
                _activeScene.LastLoggedTimestamp = _activeScene.LastSampledBpm.Timestamp;
            }
        }

        if (_activeScene.BpmEntries.Count > 0)
        {
            WriteSceneBeats(_activeScene);
        }

        _activeScene = null;
    }

    public void EndSession()
    {
        EndScene();
        _sessionFolder = null;
        _sampleRate = 0;

        while (_leftQueue.TryDequeue(out _)) { }
        while (_rightQueue.TryDequeue(out _)) { }
    }

    public void AppendAudioFrame(float[] left, float[] right)
    {
        if (_activeScene == null || left == null || right == null)
        {
            return;
        }

        _leftQueue.Enqueue(left);
        _rightQueue.Enqueue(right);
    }

    public void AppendBpm(double timestamp, float shortTermBpm, float emaBpm)
    {
        if (_activeScene == null)
        {
            return;
        }

        var entry = new BpmEntry
        {
            Timestamp = timestamp,
            ShortBpm = shortTermBpm,
            EmaBpm = emaBpm
        };

        _activeScene.LastSampledBpm = entry;
        _activeScene.HasLastSample = true;

        var shouldLog = _activeScene.BpmEntries.Count == 0 ||
                        timestamp - _activeScene.LastLoggedTimestamp >= 5.0;
        if (!shouldLog)
        {
            return;
        }

        _activeScene.LastLoggedTimestamp = timestamp;

        _activeScene.BpmEntries.Add(entry);
    }

    private void LateUpdate()
    {
        FlushPendingFrames();
    }

    private void FlushPendingFrames()
    {
        if (_activeScene == null)
        {
            while (_leftQueue.TryDequeue(out _) && _rightQueue.TryDequeue(out _)) { }
            return;
        }

        while (_leftQueue.TryDequeue(out var left) && _rightQueue.TryDequeue(out var right))
        {
            if (left == null || right == null)
            {
                continue;
            }

            var length = Mathf.Min(left.Length, right.Length);
            AppendArray(_activeScene.LeftChannel, left, length);
            AppendArray(_activeScene.RightChannel, right, length);
        }
    }

    private void WriteSceneAudio(SceneBuffer scene)
    {
        if (string.IsNullOrEmpty(_sessionFolder) || _sampleRate <= 0)
        {
            return;
        }

        var path = Path.Combine(_sessionFolder, $"{scene.SceneId}_raw.wav");
        using (var stream = new BinaryWriter(File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read)))
        {
            WriteWavHeaderPlaceholder(stream, _sampleRate);

            var samples = Mathf.Min(scene.LeftChannel.Count, scene.RightChannel.Count);
            for (int i = 0; i < samples; i++)
            {
                var left = FloatToPcm16(scene.LeftChannel[i]);
                var right = FloatToPcm16(scene.RightChannel[i]);
                stream.Write(left);
                stream.Write(right);
            }

            FinalizeWavHeader(stream, samples, _sampleRate);
        }
    }

    private void WriteSceneBeats(SceneBuffer scene)
    {
        if (string.IsNullOrEmpty(_sessionFolder))
        {
            return;
        }

        var path = Path.Combine(_sessionFolder, $"{scene.SceneId}_bpm.csv");
        using (var writer = new StreamWriter(File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read), Encoding.UTF8))
        {
            writer.WriteLine("timestamp,short_bpm,ema_bpm");
            foreach (var entry in scene.BpmEntries)
            {
                writer.WriteLine($"{entry.Timestamp:F3},{entry.ShortBpm:F2},{entry.EmaBpm:F2}");
            }
        }
    }

    private string BuildSessionFolder(string sessionId)
    {
        var folder = string.IsNullOrEmpty(sessionId) ? "session" : sessionId;
        if (includeTimestampInFolder)
        {
            folder += "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }

        return Path.Combine(Application.persistentDataPath, rootFolderName, folder);
    }

    private static void AppendArray(List<float> target, float[] source, int length)
    {
        for (int i = 0; i < length; i++)
        {
            target.Add(source[i]);
        }
    }

    private static short FloatToPcm16(float value)
    {
        var clamped = Mathf.Clamp(value, -1f, 1f);
        return (short)Mathf.RoundToInt(clamped * short.MaxValue);
    }

    private static void WriteWavHeaderPlaceholder(BinaryWriter writer, int sampleRate)
    {
        var bytesPerSample = sizeof(short) * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(0); // placeholder for chunk size
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16); // PCM header length
        writer.Write((short)1); // PCM format
        writer.Write((short)2); // stereo
        writer.Write(sampleRate);
        writer.Write(sampleRate * bytesPerSample);
        writer.Write((short)bytesPerSample);
        writer.Write((short)(sizeof(short) * 8));
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(0); // placeholder for data size
    }

    private static void FinalizeWavHeader(BinaryWriter writer, int sampleCountPerChannel, int sampleRate)
    {
        var fileLength = writer.BaseStream.Length;
        var dataSize = sampleCountPerChannel * sizeof(short) * 2;
        writer.BaseStream.Seek(4, SeekOrigin.Begin);
        writer.Write((int)(fileLength - 8));
        writer.BaseStream.Seek(24, SeekOrigin.Begin);
        writer.Write(sampleRate * sizeof(short) * 2);
        writer.BaseStream.Seek(40, SeekOrigin.Begin);
        writer.Write(dataSize);
        writer.BaseStream.Seek(fileLength, SeekOrigin.Begin);
    }
}

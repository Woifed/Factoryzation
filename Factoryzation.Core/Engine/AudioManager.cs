using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Factoryzation.Core.Models;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.Vorbis;

namespace Factoryzation.Core.Engine;

public sealed class AudioManager : IDisposable
{
    private WaveOutEvent? _outputDevice;
    private VorbisWaveReader? _vorbisReader;
    private VolumeSampleProvider? _volumeProvider;
    private bool _initialized;
    private float _volume = 1.0f;

    private List<string> _musicFiles = new();
    private List<int> _playlistOrder = new();
    private HashSet<int> _playedIndices = new();
    private int _playlistPosition;
    private bool _playlistActive;
    private float _nextTrackDelay;
    private bool _waitingForNextTrack;

    private static readonly Random SharedRng = new();

    public bool Initialize(float masterVolume = 1.0f)
    {
        try
        {
            _volume = masterVolume;
            _initialized = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool LoadMusic(string relativePath, ResourceLocator locator)
    {
        if (!_initialized) return false;

        try
        {
            string fullPath = locator.Resolve(relativePath);
            return LoadMusicFromFile(fullPath);
        }
        catch
        {
            return false;
        }
    }

    public bool LoadMusicFromFile(string fullPath)
    {
        if (!_initialized) return false;

        try
        {
            Stop();
            CleanupPlayback();

            _vorbisReader = new VorbisWaveReader(fullPath);
            _volumeProvider = new VolumeSampleProvider(_vorbisReader.ToSampleProvider())
            {
                Volume = _volume
            };

            _outputDevice = new WaveOutEvent();
            _outputDevice.Init(_volumeProvider);
            _outputDevice.Play();

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartPlaylist(ResourceLocator locator)
    {
        _musicFiles.Clear();
        foreach (string ext in new[] { "*.ogg" })
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "Sounds");
            if (!Directory.Exists(dir))
            {
                string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
                dir = Path.Combine(projectDir, "Sounds");
            }
            if (Directory.Exists(dir))
            {
                _musicFiles.AddRange(Directory.GetFiles(dir, ext).OrderBy(_ => SharedRng.Next()));
            }
        }

        if (_musicFiles.Count == 0) return;

        _playedIndices.Clear();
        _playlistActive = true;
        _waitingForNextTrack = false;
        _nextTrackDelay = 0f;
        BuildShuffledQueue();
        PlayCurrentTrack();
    }

    public void StopPlaylist()
    {
        _playlistActive = false;
        _waitingForNextTrack = false;
        _nextTrackDelay = 0f;
        Stop();
        CleanupPlayback();
    }

    public void Update(float dt)
    {
        if (!_playlistActive) return;

        if (_waitingForNextTrack)
        {
            _nextTrackDelay -= dt;
            if (_nextTrackDelay <= 0f)
            {
                _waitingForNextTrack = false;
                PlayCurrentTrack();
            }
            return;
        }

        if (_outputDevice == null || _outputDevice.PlaybackState != PlaybackState.Playing)
        {
            _waitingForNextTrack = true;
            _nextTrackDelay = 10f;
        }
    }

    private void BuildShuffledQueue()
    {
        _playlistOrder.Clear();
        for (int i = 0; i < _musicFiles.Count; i++)
        {
            _playlistOrder.Add(i);
        }
        for (int i = _playlistOrder.Count - 1; i > 0; i--)
        {
            int j = SharedRng.Next(i + 1);
            (_playlistOrder[i], _playlistOrder[j]) = (_playlistOrder[j], _playlistOrder[i]);
        }
        _playlistPosition = 0;
    }

    private void PlayCurrentTrack()
    {
        if (!_playlistActive || _musicFiles.Count == 0) return;

        if (_playedIndices.Count >= _musicFiles.Count)
        {
            _playedIndices.Clear();
            BuildShuffledQueue();
        }

        int fileIndex = _playlistOrder[_playlistPosition];
        _playedIndices.Add(fileIndex);
        _playlistPosition++;

        if (_playlistPosition >= _playlistOrder.Count)
        {
            BuildShuffledQueue();
        }

        try
        {
            LoadMusicFromFile(_musicFiles[fileIndex]);
        }
        catch
        {
            // skip broken file, try next on next update
        }
    }

    public void SetVolume(float volume)
    {
        _volume = System.Math.Clamp(volume, 0f, 1f);
        if (_volumeProvider != null)
            _volumeProvider.Volume = _volume;
    }

    public bool IsPlaying => _outputDevice?.PlaybackState == PlaybackState.Playing;

    public void Play() => _outputDevice?.Play();

    public void Pause() => _outputDevice?.Pause();

    public void Stop() => _outputDevice?.Stop();

    public void UpdateVolume(float masterVolume) => SetVolume(masterVolume);

    private void CleanupPlayback()
    {
        _outputDevice?.Stop();
        _outputDevice?.Dispose();
        _outputDevice = null;
        _volumeProvider = null;
        _vorbisReader?.Dispose();
        _vorbisReader = null;
    }

    public void Dispose()
    {
        CleanupPlayback();
        _initialized = false;
    }
}

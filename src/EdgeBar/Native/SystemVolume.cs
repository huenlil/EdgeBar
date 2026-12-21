using NAudio.CoreAudioApi;

namespace EdgeBar.Native;

internal sealed class SystemVolume : IVolumeLevel
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly MMDevice _device;
    private SystemVolume(MMDeviceEnumerator enumerator, MMDevice device) { _enumerator = enumerator; _device = device; }

    public static SystemVolume? Open()
    {
        var enumerator = new MMDeviceEnumerator();
        try { var volume = new SystemVolume(enumerator, enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)); _ = volume.Level; return volume; }
        catch { enumerator.Dispose(); return null; }
    }

    public float Level => _device.AudioEndpointVolume.MasterVolumeLevelScalar;

    public bool Muted => _device.AudioEndpointVolume.Mute;

    public float? TrySetLevel(float level)
    {
        try
        {
            _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(level, 0f, 1f);
            return _device.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch { return null; }
    }

    public bool? TrySetMuted(bool muted)
    {
        try { _device.AudioEndpointVolume.Mute = muted; return _device.AudioEndpointVolume.Mute; }
        catch { return null; }
    }

    public void Dispose() { try { _device.Dispose(); } catch { } _enumerator.Dispose(); }
}

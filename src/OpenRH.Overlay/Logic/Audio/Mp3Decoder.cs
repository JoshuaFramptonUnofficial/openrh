using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OpenRH.API.Assets;

namespace OpenRH.Overlay.Logic.Audio;

/// <summary>Lets Windows (Media Foundation) decode MP3 files. Windows N and some Linux setups come without it.</summary>
[SupportedOSPlatform("windows")]
internal static class Mp3Decoder
{
    private const int Version = 0x00020070;
    private const int AllStreams = -2;
    private const int FirstAudioStream = -3;
    private const int StreamError = 1;
    private const int EndOfStream = 2;

    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSamples = new("00000003-0000-0010-8000-00aa00389b71");

    public static WavPcmData Decode(string path, Action<int, int, long> checkSize)
    {
        try
        {
            Marshal.ThrowExceptionForHR(MFStartup(Version, 0));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            throw new InvalidDataException("this PC has no MP3 support; save it as WAV or OGG", ex);
        }

        try
        {
            return Read(path, checkSize);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException or DllNotFoundException)
        {
            throw new InvalidDataException("it is not a WAV, OGG or MP3 file, or it is damaged", ex);
        }
        finally
        {
            MFShutdown();
        }
    }

    private static WavPcmData Read(string path, Action<int, int, long> checkSize)
    {
        MFCreateSourceReaderFromURL(path, IntPtr.Zero, out var reader);
        try
        {
            reader.SetStreamSelection(AllStreams, false);
            reader.SetStreamSelection(FirstAudioStream, true);
            MFCreateMediaType(out var wanted);
            wanted.SetGUID(MajorType, Audio);
            wanted.SetGUID(SubType, FloatSamples);
            reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, wanted);
            reader.GetCurrentMediaType(FirstAudioStream, out var actual);
            actual.GetUINT32(Channels, out var channels);
            actual.GetUINT32(SampleRate, out var sampleRate);
            Marshal.ReleaseComObject(wanted);
            Marshal.ReleaseComObject(actual);

            var samples = new List<float[]>();
            long count = 0;
            while (true)
            {
                reader.ReadSample(FirstAudioStream, 0, out _, out var flags, out _, out var sample);
                if (sample is not null)
                {
                    try
                    {
                        var part = Copy(sample);
                        samples.Add(part);
                        count += part.Length;
                        checkSize(channels, sampleRate, Math.Max(1, count / channels));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(sample);
                    }
                }

                // The reader must not be called again after an error; it might never reach the end.
                if ((flags & StreamError) != 0)
                {
                    throw new InvalidDataException("the file is damaged");
                }

                if ((flags & EndOfStream) != 0)
                {
                    break;
                }
            }

            var all = new float[count];
            var at = 0;
            foreach (var part in samples)
            {
                part.CopyTo(all, at);
                at += part.Length;
            }

            return new WavPcmData(channels, sampleRate, all);
        }
        finally
        {
            Marshal.ReleaseComObject(reader);
        }
    }

    private static float[] Copy(IMFSample sample)
    {
        sample.ConvertToContiguousBuffer(out var buffer);
        try
        {
            buffer.Lock(out var data, out _, out var bytes);
            var part = new float[bytes / sizeof(float)];
            Marshal.Copy(data, part, 0, part.Length);
            buffer.Unlock();
            return part;
        }
        finally
        {
            Marshal.ReleaseComObject(buffer);
        }
    }

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", PreserveSig = false)]
    private static extern void MFCreateMediaType(out IMFMediaType type);

    [DllImport("mfreadwrite.dll", PreserveSig = false)]
    private static extern void MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes, out IMFSourceReader reader);

    // COM calls methods by position, so the ones that are not used still have to be here.
    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        void GetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
        void SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeMediaType(int stream, int index, out IMFMediaType type);
        void GetCurrentMediaType(int stream, out IMFMediaType type);
        void SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
        void SetCurrentPosition(in Guid format, IntPtr position);
        void ReadSample(int stream, int control, out int actualStream, out int flags, out long time, out IMFSample? sample);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType
    {
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        void GetUINT32(in Guid key, out int value);
        void GetUINT64();
        void GetDouble();
        void GetGUID();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        void SetUINT32();
        void SetUINT64();
        void SetDouble();
        void SetGUID(in Guid key, in Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample
    {
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        void GetUINT32();
        void GetUINT64();
        void GetDouble();
        void GetGUID();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        void SetUINT32();
        void SetUINT64();
        void SetDouble();
        void SetGUID();
        void SetString();
        void SetBlob();
        void SetUnknown();
        void LockStore();
        void UnlockStore();
        void GetCount();
        void GetItemByIndex();
        void CopyAllItems();
        void GetSampleFlags();
        void SetSampleFlags();
        void GetSampleTime();
        void SetSampleTime();
        void GetSampleDuration();
        void SetSampleDuration();
        void GetBufferCount();
        void GetBufferByIndex();
        void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        void Lock(out IntPtr data, out int maxLength, out int currentLength);
        void Unlock();
    }
}

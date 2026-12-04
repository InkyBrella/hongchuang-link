using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace HongChuangLink.Media;

public sealed record Nv12Frame(int Width, int Height, ReadOnlyMemory<byte> Pixels);

[SupportedOSPlatform("windows")]
public static class MediaFoundationH264
{
    private static readonly Guid DecoderClass = new("62CE7E72-4C71-4D20-B15D-452831A87D9D");
    private const int InProcessServer = 1;
    private const int ApartmentAlreadyInitialized = unchecked((int)0x80010106);
    private const long FrameDuration = TimeSpan.TicksPerSecond / 30;

    // M0 probe for a finite 30 fps Annex B stream, submitted one access unit at a time.
    public static IReadOnlyList<Nv12Frame> Decode(IReadOnlyList<byte[]> accessUnits)
    {
        ArgumentNullException.ThrowIfNull(accessUnits);
        if (accessUnits.Count == 0)
        {
            throw new ArgumentException("Provide at least one H.264 access unit.", nameof(accessUnits));
        }

        int apartment = CoInitializeEx(0, 0);
        if (apartment < 0 && apartment != ApartmentAlreadyInitialized)
        {
            Marshal.ThrowExceptionForHR(apartment);
        }

        try
        {
            MediaFactory.MFStartup(false).CheckError();
            try
            {
                return DecodeStream(accessUnits);
            }
            finally
            {
                MediaFactory.MFShutdown().CheckError();
            }
        }
        finally
        {
            if (apartment >= 0)
            {
                CoUninitialize();
            }
        }
    }

    private static IReadOnlyList<Nv12Frame> DecodeStream(IReadOnlyList<byte[]> accessUnits)
    {
        var interfaceId = typeof(IMFTransform).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(DecoderClass, 0, InProcessServer, interfaceId, out nint pointer));
        using var decoder = new IMFTransform(pointer);
        using var inputType = MediaFactory.MFCreateMediaType();
        inputType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video).CheckError();
        inputType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264).CheckError();
        decoder.SetInputType(0, inputType, 0);
        var dimensions = SelectNv12(decoder);
        var frames = new List<Nv12Frame>();

        decoder.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        decoder.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
        try
        {
            for (int index = 0; index < accessUnits.Count; index++)
            {
                byte[] accessUnit = accessUnits[index];
                if (accessUnit is null || accessUnit.Length == 0)
                {
                    throw new ArgumentException("H.264 access units must contain data.", nameof(accessUnits));
                }

                using var buffer = MediaFactory.MFCreateMemoryBuffer(accessUnit.Length);
                buffer.Lock(out nint bytes, out _, out _);
                try
                {
                    Marshal.Copy(accessUnit, 0, bytes, accessUnit.Length);
                }
                finally
                {
                    buffer.Unlock();
                }
                buffer.CurrentLength = accessUnit.Length;
                using var sample = MediaFactory.MFCreateSample();
                sample.AddBuffer(buffer);
                sample.SampleTime = index * FrameDuration;
                sample.SampleDuration = FrameDuration;

                decoder.ProcessInput(0, sample, 0);
                ReadAvailableFrames(decoder, frames, ref dimensions);
            }

            decoder.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0);
            decoder.ProcessMessage(TMessageType.MessageCommandDrain, 0);
            ReadAvailableFrames(decoder, frames, ref dimensions);
        }
        finally
        {
            decoder.ProcessMessage(TMessageType.MessageNotifyEndStreaming, 0);
        }

        return frames.Count > 0 ? frames : throw new InvalidDataException("The H.264 input produced no frames.");
    }

    private static (int Width, int Height) SelectNv12(IMFTransform decoder)
    {
        for (int index = 0; ; index++)
        {
            using var type = decoder.GetOutputAvailableType(0, index);
            if (type.GetGUID(MediaTypeAttributeKeys.Subtype) != VideoFormatGuids.NV12)
            {
                continue;
            }

            decoder.SetOutputType(0, type, 0);
            ulong size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
            return (checked((int)(size >> 32)), checked((int)(size & uint.MaxValue)));
        }
    }

    private static void ReadAvailableFrames(IMFTransform decoder, List<Nv12Frame> frames,
        ref (int Width, int Height) dimensions)
    {
        while (true)
        {
            var info = decoder.GetOutputStreamInfo(0);
            var flags = (OutputStreamInfoFlags)info.Flags;
            using var supplied = flags.HasFlag(OutputStreamInfoFlags.OutputStreamProvidesSamples) ||
                flags.HasFlag(OutputStreamInfoFlags.OutputStreamCanProvideSamples)
                ? null
                : MediaFactory.MFCreateSample();
            if (supplied is not null)
            {
                using var buffer = info.Alignment == 0
                    ? MediaFactory.MFCreateMemoryBuffer(info.Size)
                    : MediaFactory.MFCreateAlignedMemoryBuffer(info.Size, info.Alignment - 1);
                supplied.AddBuffer(buffer);
            }

            var output = new OutputDataBuffer { StreamID = 0, Sample = supplied };
            var result = decoder.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
            using var events = output.Events;
            using var returned = supplied is null ? output.Sample : null;
            if (result == ResultCode.TransformNeedMoreInput)
            {
                return;
            }
            if (result == ResultCode.TransformStreamChange)
            {
                dimensions = SelectNv12(decoder);
                continue;
            }

            result.CheckError();
            frames.Add(CopyFrame(output.Sample, dimensions.Width, dimensions.Height));
        }
    }

    private static Nv12Frame CopyFrame(IMFSample sample, int width, int height)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        using var image = buffer.QueryInterfaceOrNull<IMF2DBuffer>();
        byte[] pixels = new byte[checked(width * height * 3 / 2)];
        if (image is not null)
        {
            image.ContiguousCopyTo(pixels, pixels.Length);
        }
        else
        {
            buffer.Lock(out nint bytes, out _, out int length);
            try
            {
                if (length != pixels.Length)
                {
                    throw new InvalidDataException("The decoder returned an unexpected NV12 buffer size.");
                }
                Marshal.Copy(bytes, pixels, 0, length);
            }
            finally
            {
                buffer.Unlock();
            }
        }
        return new Nv12Frame(width, height, pixels);
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, int flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid classId, nint outer, int context, in Guid interfaceId,
        out nint instance);
}

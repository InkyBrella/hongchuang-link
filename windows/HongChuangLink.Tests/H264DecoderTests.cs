using System.Runtime.Versioning;
using HongChuangLink.Media;

internal static class H264DecoderTests
{
    // Generated with libx264 from 64x64 solid colors at 30 fps. Each sample contains an IDR and its SPS/PPS.
    private const string Header =
        "000000010910000000016742C00ADC426C0440000003004000000F03C489E00000000168CE0FC8";

    private static readonly byte[] Red = Convert.FromHexString(Header +
        "0000016588843A118A000218F1C00040F63800087949C9C9D75D75D75D75D75D75E0");
    private static readonly byte[] Blue = Convert.FromHexString(Header +
        "0000016588843A118A00023171C00043CA38000805C9C9C9D75D75D75D75D75D75E0");

    [SupportedOSPlatform("windows")]
    public static void Run()
    {
        var frames = MediaFoundationH264.Decode([Red, Blue]);
        if (frames.Count != 2)
        {
            throw new InvalidOperationException($"Expected two decoded frames, got {frames.Count}.");
        }

        RequireFrame(frames[0], luma: 81, u: 90, v: 240);
        RequireFrame(frames[1], luma: 41, u: 240, v: 110);

        try
        {
            // An access-unit delimiter with no sequence information cannot yield a frame.
            MediaFoundationH264.Decode([Convert.FromHexString("000000010910")]);
            throw new InvalidOperationException("Expected incomplete H.264 data to fail.");
        }
        catch (InvalidDataException)
        {
            var recovered = MediaFoundationH264.Decode([Blue]);
            RequireFrame(recovered.Single(), luma: 41, u: 240, v: 110);
        }

        Console.WriteLine("PASS: Media Foundation H.264 decode, NV12 pixels, drain, and decoder restart after invalid input.");
    }

    private static void RequireFrame(Nv12Frame frame, byte luma, byte u, byte v)
    {
        const int side = 64;
        const int lumaLength = side * side;
        var data = frame.Pixels.Span;
        if (frame.Width != side || frame.Height != side || data.Length != lumaLength * 3 / 2 ||
            data[0] != luma || data[lumaLength - 1] != luma || data[lumaLength] != u ||
            data[lumaLength + 1] != v || data[^2] != u || data[^1] != v)
        {
            throw new InvalidOperationException("Unexpected NV12 dimensions or pixel values.");
        }
    }
}

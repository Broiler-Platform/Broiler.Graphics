using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.Media;
using Broiler.Media.Image;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Graphics.Tests;

/// <summary>
/// Whose pixels are whose, on the way from a file to a bitmap or a renderer and back. A copy is made
/// where a caller goes on to use its pixels, and nowhere else: a photo has tens of MB of them.
/// </summary>
internal static class ImageOwnershipTests
{
    private const int Size = 600;
    private const int PixelBytes = Size * Size * BPixelBuffer.BytesPerPixel;

    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("An image is the same from bytes, a span, a file or any stream", DecodesFromEverywhere));
        tests.Add(("A decoded bitmap can be changed without changing the next one", DecodedBitmapsAreIndependent));
        tests.Add(("Encoding leaves the bitmap alone, and later changes leave the file alone", EncodingTakesASnapshot));
        tests.Add(("A renderer keeps pixels as they were given to it", RendererKeepsItsOwnPixels));
        tests.Add(("Decoding and encoding make no needless copies", MakesNoNeedlessCopies));
    }

    private static void DecodesFromEverywhere()
    {
        byte[] file = Picture().Encode();
        byte[] expected = Picture().CopyRgba();

        Check("bytes", BBitmap.Decode(file));
        Check("a span", BBitmap.Decode(new ReadOnlySpan<byte>([0, .. file, 0], 1, file.Length)));

        // A stream in memory is read from its beginning, wherever it is: it has often just been written.
        var written = new MemoryStream();
        written.Write(file);
        Check("a stream that was just written", BBitmap.Decode(written));
        AssertEx.AreEqual(file.Length, (int)written.Position, "Its position stays.");
        Check("a stream over bytes", BBitmap.Decode(new MemoryStream(file)));
        Check("a stream over some of the bytes", BBitmap.Decode(new MemoryStream([0, 0, .. file, 0], 2, file.Length)));
        Check("the same, and visible", BBitmap.Decode(new MemoryStream([0, 0, .. file, 0], 2, file.Length, writable: false, publiclyVisible: true)));

        // Any other stream is read from where it is.
        Check("a stream that cannot seek", BBitmap.Decode(new OneWayStream(file)));
        string path = Path.Combine(Path.GetTempPath(), "broiler-image-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(path, [1, 2, 3, .. file]);
            using (FileStream stream = File.OpenRead(path))
            {
                stream.Position = 3;
                Check("a file from its fourth byte", BBitmap.Decode(stream));
                AssertEx.Throws<NotSupportedException>(() => BBitmap.Decode(stream), "At its end there is no image.");
            }

            Picture().Save(path);
            Check("a file", BBitmap.Decode(path));
        }
        finally
        {
            File.Delete(path);
        }

        void Check(string from, BBitmap bitmap)
        {
            using (bitmap)
            {
                AssertEx.AreEqual((7, 5), (bitmap.Width, bitmap.Height), from);
                AssertEx.IsTrue(bitmap.Rgba.SequenceEqual(expected), $"from {from}");
            }
        }
    }

    private static void DecodedBitmapsAreIndependent()
    {
        byte[] file = Picture().Encode();
        byte[] before = [.. file];
        using BBitmap first = BBitmap.Decode(file);
        first.Clear(BColor.Red);
        using BBitmap second = BBitmap.Decode(file);

        AssertEx.IsTrue(second.Rgba.SequenceEqual(Picture().Rgba));
        AssertEx.IsTrue(file.AsSpan().SequenceEqual(before), "The file's bytes are only read.");
    }

    private static void EncodingTakesASnapshot()
    {
        using BBitmap bitmap = Picture();
        var codec = new RecordingCodec();
        byte[] file = WithCodec(codec, () => bitmap.Encode());
        AssertEx.IsTrue(bitmap.Rgba.SequenceEqual(Picture().Rgba));
        AssertEx.AreEqual(RecordingCodec.Header.Length, file.Length);

        // Not even a codec that writes to the pixels it is given reaches the bitmap, nor the other way round.
        byte[] given = codec.Encoded!.FirstFrame.Rgba;
        AssertEx.IsTrue(given.AsSpan().SequenceEqual(bitmap.Rgba));
        bitmap.Clear(BColor.Red);
        AssertEx.IsTrue(given.AsSpan().SequenceEqual(Picture().Rgba));
        given.AsSpan().Clear();
        AssertEx.AreEqual(BColor.Red, bitmap.GetPixel(0, 0));
    }

    private static void RendererKeepsItsOwnPixels()
    {
        using var renderer = new BImageRenderer();
        BPixelBuffer pixels = Picture().ToPixelBuffer();
        BImageHandle fromPixels = renderer.CreateImage(pixels);
        pixels.Rgba.AsSpan().Clear();
        BImageHandle fromFile = renderer.CreateImage(Picture().Encode());

        foreach (BImageHandle image in new[] { fromPixels, fromFile })
        {
            var bounds = new BRect(0, 0, 7, 5);
            var list = new BRenderList();
            list.DrawImage(image, bounds, bounds);
            using BBitmap drawn = renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(7, 5)), new BFrameContext(BColor.White));
            AssertEx.AreEqual(new BSize(7, 5), image.PixelSize);
            AssertEx.IsTrue(drawn.Rgba.SequenceEqual(Picture().Rgba));
        }
    }

    /// <summary>
    /// Counted with a codec that hands out pixels it has already, so that all memory taken is that of the
    /// way there and back. Its <see cref="ImageBuffer"/> always copies what it is made from.
    /// </summary>
    private static void MakesNoNeedlessCopies()
    {
        using var bitmap = new BBitmap(Size, Size);
        using var renderer = new BImageRenderer();
        byte[] file = [.. RecordingCodec.Header];
        AssertCopies(0, Allocated(() => BBitmap.Decode(file)), "Decoding");
        AssertCopies(0, Allocated(() => renderer.CreateImage(file)), "Adding an encoded image to a renderer");
        AssertCopies(1, Allocated(() => renderer.CreateImage(bitmap.ToPixelBuffer(copy: false))), "Adding pixels, which stay the caller's");
        AssertCopies(1, Allocated(() => bitmap.Encode()), "Encoding");

        // The bytes of a file are read where they are, too. What the codec takes to read them is left out.
        byte[] large = [.. RecordingCodec.Header, .. new byte[PixelBytes]];
        long codec = Allocated(() => BBitmap.Decode(large));
        AssertCopies(1, Allocated(() => BBitmap.Decode(large.AsSpan())) - codec, "Decoding a span, which no stream can read from");
        AssertCopies(0, Allocated(() => BBitmap.Decode(new MemoryStream(large, 0, large.Length, writable: false, publiclyVisible: true))) - codec, "Decoding a stream over bytes");

        using var stream = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        stream.Write(large);
        AssertCopies(1, Allocated(() => { stream.Position = 0; BBitmap.Decode(stream); }) - codec, "Decoding a file's stream, which is read into memory once");
    }

    private static void AssertCopies(int expected, long allocated, string what)
    {
        double copies = allocated / (double)PixelBytes;
        AssertEx.IsTrue(Math.Abs(copies - expected) < 0.3, $"{what} should copy {expected} time(s), but took the memory of {copies:F1}.");
    }

    /// <summary>The bytes an action allocates, after a first time to warm up.</summary>
    private static long Allocated(Action action)
    {
        var codec = new RecordingCodec { Decoded = ImageSequence.Static(new ImageBuffer(Size, Size, new byte[PixelBytes])) };
        return WithCodec(codec, () =>
        {
            action();
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });
    }

    /// <summary>A picture in which no two pixels are the same, and all are opaque.</summary>
    private static BBitmap Picture()
    {
        var bitmap = new BBitmap(7, 5);
        for (int i = 0; i < 35; i++)
            bitmap.SetPixel(i % 7, i / 7, new BColor((byte)(i * 7), (byte)(255 - i), (byte)(i * 3), 255));

        return bitmap;
    }

    /// <summary>Runs with another codec in place of the registered ones. The registration is process-wide.</summary>
    private static T WithCodec<T>(ImageCodec codec, Func<T> action)
    {
        MediaCodecCatalog registered = BImageCodecs.Catalog;
        BImageCodecs.Use(new MediaCodecCatalog([codec]));
        try
        {
            return action();
        }
        finally
        {
            BImageCodecs.Use(registered);
        }
    }

    /// <summary>A codec that decodes to what it was told to, and keeps what it is told to encode.</summary>
    private sealed class RecordingCodec() : ImageCodec(new MediaCodecDescriptor(
        new MediaCodecId("test.recording"), "Recording", MediaKind.Image, MediaCodecCapabilities.Decode | MediaCodecCapabilities.Encode,
        [new MediaFormatDescriptor("Test", [ImageEncodeFormat.Png.GetMimeType()])]))
    {
        public static ReadOnlySpan<byte> Header => "test image"u8;

        public ImageSequence? Decoded { get; init; }

        public ImageSequence? Encoded { get; private set; }

        public override ValueTask<MediaProbeResult> ProbeAsync(MediaProbeRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(request.Prefix.Span.StartsWith(Header)
                ? MediaProbeResult.Match(MediaKind.Image, MediaProbeConfidence.Certain, "Test")
                : MediaProbeResult.NoMatch(MediaKind.Image));

        protected override ImageSequence DecodeCore(ReadOnlySpan<byte> data, ImageDecodeOptions options) => Decoded!;

        public override ValueTask EncodeAsync(ImageSequence sequence, Stream output, ImageEncodeOptions? options = null, CancellationToken cancellationToken = default)
        {
            Encoded = sequence;
            output.Write(Header);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A stream that can only be read once, a few bytes at a time, as from a network.</summary>
    private sealed class OneWayStream(byte[] bytes) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            count = Math.Min(Math.Min(count, 100), bytes.Length - _position);
            bytes.AsSpan(_position, count).CopyTo(buffer.AsSpan(offset));
            _position += count;
            return count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/*
ImageGlass - A Fast, Seamless Photo Viewer
Copyright (C) 2010 - 2027 DUONG DIEU PHAP
Project homepage: https://imageglass.org

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/
using ImageGlass.Common.Photoing;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public sealed class LivePhotoDetectorTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ig-live-");

    private string ImagePath => Path.Combine(_directory.FullName, "motion.jpg");
    private string VideoPath => Path.Combine(_directory.FullName, "video.mp4");


    /// <summary>
    /// A missing path, tiny file or ordinary still image has no playable segment.
    /// </summary>
    [Fact]
    public void Detect_RejectsMissingAndOrdinaryFiles()
    {
        var still = new LivePhotoInfo(false, 0);
        Assert.Equal(still, LivePhotoDetector.Detect(null));
        Assert.Equal(still, LivePhotoDetector.Detect("  "));
        Assert.Equal(still, LivePhotoDetector.Detect(ImagePath));
        File.WriteAllBytes(ImagePath, new byte[99]);
        Assert.Equal(still, LivePhotoDetector.Detect(ImagePath));
        File.WriteAllBytes(ImagePath, new byte[512]);
        Assert.Equal(still, LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// The video starts outside the tail scan so detection must use the XMP offset.
    /// </summary>
    [Theory]
    [InlineData("GCamera:MotionPhoto=\"1\" GCamera:MotionPhotoVideoOffset=\"90000\"")]
    [InlineData("GCamera:MicroVideo=\"1\" GCamera:MicroVideoOffset=\"90000\"")]
    [InlineData("Camera:MotionPhoto='1' <Item Item:Length=\"90000\" Item:Semantic=\"MotionPhoto\"/>")]
    [InlineData("Camera:MotionPhoto=\"1\" <Item Item:Length=\"42\"/><Item Item:Semantic=\"MotionPhoto\" Item:Length=\"90000\"/>")]
    [InlineData("Camera:MotionPhoto=\"1\" MotionPhotoVideoOffset=\"bad\" MicroVideoOffset=\"90000\"")]
    public void Detect_ReadsMotionPhotoMetadata(string xmp)
    {
        var bytes = new byte[512 + 90000];
        Encoding.UTF8.GetBytes(xmp).CopyTo(bytes, 0);
        WriteHeader(bytes, 512);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.Equal(new LivePhotoInfo(true, 90000), LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// HEIF-family containers can carry metadata beyond the JPEG header scan limit.
    /// </summary>
    [Theory]
    [InlineData(".heif", true)]
    [InlineData(".HEIC", true)]
    [InlineData(".hif", true)]
    [InlineData(".avif", true)]
    [InlineData(".jpg", false)]
    public void Detect_UsesExtendedHeaderForHeif(string extension, bool expected)
    {
        var path = Path.ChangeExtension(ImagePath, extension);
        var bytes = new byte[160000];
        "MotionPhoto=\"1\" MotionPhotoVideoOffset=\"80000\""u8.CopyTo(bytes.AsSpan(70000));
        WriteHeader(bytes, 80000);
        File.WriteAllBytes(path, bytes);

        Assert.Equal(new LivePhotoInfo(expected, expected ? 80000 : 0), LivePhotoDetector.Detect(path));
    }


    /// <summary>
    /// Untrusted XMP offsets must point to an actual embedded file-type box.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("4")]
    [InlineData("80000")]
    [InlineData("999999999999999999999")]
    [InlineData("invalid")]
    public void Detect_RejectsBadXmpOffsets(string offset)
    {
        var bytes = new byte[100000];
        Encoding.ASCII.GetBytes($"MotionPhoto=\"1\" MicroVideoOffset=\"{offset}\"").CopyTo(bytes, 0);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.Equal(new LivePhotoInfo(false, 0), LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// A bad metadata offset does not hide a valid tail signature.
    /// </summary>
    [Fact]
    public void Detect_FallsBackToTailAndSkipsInvalidBoxes()
    {
        var bytes = new byte[100000];
        "MotionPhoto=\"1\" MotionPhotoVideoOffset=\"88\""u8.CopyTo(bytes);
        WriteHeader(bytes, 50000, 7);
        WriteHeader(bytes, 60000, 1024);
        WriteHeader(bytes, 90000);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.Equal(new LivePhotoInfo(true, 10000), LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// A container's own file-type header at byte zero is not an embedded video.
    /// </summary>
    [Fact]
    public void Detect_IgnoresPrimaryContainerHeader()
    {
        var bytes = new byte[512];
        WriteHeader(bytes, 0);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.False(LivePhotoDetector.Detect(ImagePath).IsLivePhoto);
    }


    /// <summary>
    /// Samsung markers can occur inside the final block or before it in a larger file.
    /// </summary>
    [Theory]
    [InlineData(512)]
    [InlineData(140000)]
    public void Detect_FindsSamsungVideoAfterMarker(int length)
    {
        var bytes = new byte[length];
        "MotionPhoto_Data"u8.CopyTo(bytes.AsSpan(128));
        WriteHeader(bytes, 150);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.Equal(new LivePhotoInfo(true, length - 150), LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// A split marker and its absolute mpv2 offsets must survive the reverse scanner's chunk boundary.
    /// </summary>
    [Theory]
    [InlineData(2048, 120000, true)]
    [InlineData(0, 120000, false)]
    [InlineData(2048, 0, false)]
    [InlineData(2048, 400000, false)]
    public void Detect_ValidatesSamsungMpv2Bounds(int start, int length, bool expected)
    {
        const int boundary = 1024;
        var bytes = new byte[boundary + 256 * 1024 + 65536];
        var marker = bytes.AsSpan(boundary - 8);
        "MotionPhoto_Datampv2"u8.CopyTo(marker);
        BinaryPrimitives.WriteInt32BigEndian(marker[20..], start);
        BinaryPrimitives.WriteInt32BigEndian(marker[24..], length);
        WriteHeader(bytes, 2048);
        File.WriteAllBytes(ImagePath, bytes);

        Assert.Equal(new LivePhotoInfo(expected, expected ? bytes.Length - start : 0), LivePhotoDetector.Detect(ImagePath));
    }


    /// <summary>
    /// Extraction copies exactly the embedded bytes across buffer boundaries and registers the output for cleanup.
    /// </summary>
    [Fact]
    public async Task ExtractEmbeddedVideoAsync_CopiesOnlyTheVideoAndCleansUp()
    {
        var bytes = new byte[128 + 100000];
        "MotionPhoto=\"1\" MicroVideoOffset=\"100000\""u8.CopyTo(bytes);
        WriteHeader(bytes, 128);
        bytes[^1] = 0x7f;
        File.WriteAllBytes(ImagePath, bytes);
        var detected = LivePhotoDetector.Detect(ImagePath);

        var result = await LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, detected.EmbeddedVideoOffsetFromEnd,
            () => VideoPath, TestContext.Current.CancellationToken);

        Assert.Equal(VideoPath, result);
        Assert.Equal(bytes[128..], File.ReadAllBytes(VideoPath));
        LivePhotoDetector.CleanupTempFiles();
        LivePhotoDetector.CleanupTempFiles();
        Assert.False(File.Exists(VideoPath));
        Assert.Equal(bytes, File.ReadAllBytes(ImagePath));
    }


    /// <summary>
    /// A bad offset or invalid video signature must not create output.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(80)]
    [InlineData(513)]
    public async Task ExtractEmbeddedVideoAsync_RejectsInvalidRangeOrHeader(long offset)
    {
        File.WriteAllBytes(ImagePath, new byte[512]);

        var result = await LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, offset, TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Single(_directory.GetFiles());
    }


    /// <summary>
    /// Cancellation before the first read must not leave a temporary file.
    /// </summary>
    [Fact]
    public async Task ExtractEmbeddedVideoAsync_PropagatesCancellation()
    {
        var bytes = new byte[512];
        WriteHeader(bytes, 128);
        File.WriteAllBytes(ImagePath, bytes);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, 384, () => VideoPath, cancel.Token));
        Assert.False(File.Exists(VideoPath));
    }


    /// <summary>
    /// Cancelling after header validation must remove partial output immediately.
    /// </summary>
    [Fact]
    public async Task ExtractEmbeddedVideoAsync_CleansUpCancelledWrite()
    {
        var bytes = new byte[512];
        WriteHeader(bytes, 128);
        File.WriteAllBytes(ImagePath, bytes);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, 384, () =>
            {
                cancel.Cancel();
                return VideoPath;
            }, cancel.Token));

        Assert.False(File.Exists(VideoPath));
    }


    /// <summary>
    /// A temp name collision must leave the unrelated file intact.
    /// </summary>
    [Fact]
    public async Task ExtractEmbeddedVideoAsync_PreservesAnExistingDestination()
    {
        var bytes = new byte[512];
        WriteHeader(bytes, 128);
        File.WriteAllBytes(ImagePath, bytes);
        File.WriteAllText(VideoPath, "existing");

        var result = await LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, 384,
            () => VideoPath, TestContext.Current.CancellationToken);

        Assert.Null(result);
        LivePhotoDetector.CleanupTempFiles();
        Assert.Equal("existing", File.ReadAllText(VideoPath));
    }


    /// <summary>
    /// The source may disappear between detection and extraction.
    /// </summary>
    [Fact]
    public async Task ExtractEmbeddedVideoAsync_MissingSourceReturnsNull()
    {
        var path = await LivePhotoDetector.ExtractEmbeddedVideoAsync(ImagePath, 100, TestContext.Current.CancellationToken);

        Assert.Null(path);
    }


    /// <summary>
    /// Writes a big-endian box length and file-type signature without any media payload.
    /// </summary>
    private static void WriteHeader(byte[] data, int offset, int size = 24)
    {
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(offset), size);
        "ftypisom"u8.CopyTo(data.AsSpan(offset + 4));
    }


    /// <summary>
    /// Removes the temporary fixture and any leftover extraction output.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);
}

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
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


internal sealed class TestCodec(string id) : ICodec
{
    public string CodecId => id;
    public string CodecName => $"Test {id}";
    public int MetadataPriority { get; init; } = 1000;
    public int DecodePriority { get; init; } = 1000;
    public int EncodePriority { get; init; } = 1000;
    public IReadOnlyList<string> DecodingExtensions { get; init; } = [".raw"];
    public IReadOnlyList<string> EncodingExtensions { get; init; } = [".test"];
    public bool SupportsEncoding { get; init; } = true;
    public int DisposeCount { get; private set; }

    public Func<string, bool> MatchesMetadata { get; init; } = _ => true;
    public Func<PhotoMetadata, CodecSelectionContext, bool> MatchesDecode { get; init; } = (_, _) => true;
    public Func<string, CodecEncodeContext, bool> MatchesEncode { get; init; } = (_, _) => true;
    public Func<string, CodecEncodeContext, bool> MatchesMultiFrame { get; init; } = (_, _) => false;
    public Func<string, PhotoReadOptions?, CancellationToken, PhotoMetadata>? ReadMetadata { get; init; }
    public Func<PhotoMetadata, PhotoReadOptions, CodecSelectionContext, CancellationToken, CodecDecodeResult>? Decode { get; init; }
    public Func<CodecEncodeRequest, CancellationToken, Task<CodecEncodeResult>>? Encode { get; init; }
    public Func<CodecMultiFrameEncodeRequest, CancellationToken, Task<CodecEncodeResult>>? EncodeMultiFrame { get; init; }


    /// <summary>
    /// Probes a file before reading its metadata.
    /// </summary>
    public bool CanLoadMetadata(string filePath) => MatchesMetadata(filePath);


    /// <summary>
    /// Rejects unexpected metadata reads.
    /// </summary>
    public Task<PhotoMetadata> LoadMetadataAsync(string filePath, PhotoReadOptions? options, CancellationToken cancellationToken)
    {
        var read = ReadMetadata ?? throw new InvalidOperationException($"Unexpected metadata read by {id}");
        return Task.FromResult(read(filePath, options, cancellationToken));
    }


    /// <summary>
    /// Probes a file with the caller's preview and rendering options.
    /// </summary>
    public bool CanDecode(PhotoMetadata metadata, CodecSelectionContext context) => MatchesDecode(metadata, context);


    /// <summary>
    /// Rejects unexpected decodes.
    /// </summary>
    public Task<CodecDecodeResult> DecodeAsync(PhotoMetadata metadata, PhotoReadOptions options,
        CodecSelectionContext context, CancellationToken cancellationToken)
    {
        var decode = Decode ?? throw new InvalidOperationException($"Unexpected decode by {id}");
        return Task.FromResult(decode(metadata, options, context, cancellationToken));
    }


    /// <summary>
    /// Checks single-frame support independently of multi-frame support.
    /// </summary>
    public bool CanEncode(string destFilePath, CodecEncodeContext context) => MatchesEncode(destFilePath, context);


    /// <summary>
    /// Runs the test writer against the actual staging path.
    /// </summary>
    public Task<CodecEncodeResult> EncodeAsync(CodecEncodeRequest request, CancellationToken cancellationToken)
    {
        var encode = Encode ?? throw new InvalidOperationException($"Unexpected single-frame encode by {id}");
        return encode(request, cancellationToken);
    }


    /// <summary>
    /// Checks multi-frame support for the requested destination.
    /// </summary>
    public bool CanEncodeMultiFrame(string destFilePath, CodecEncodeContext context) => MatchesMultiFrame(destFilePath, context);


    /// <summary>
    /// Lets the writer request frames on demand.
    /// </summary>
    public Task<CodecEncodeResult> EncodeMultiFrameAsync(CodecMultiFrameEncodeRequest request, CancellationToken cancellationToken)
    {
        var encode = EncodeMultiFrame ?? throw new InvalidOperationException($"Unexpected multi-frame encode by {id}");
        return encode(request, cancellationToken);
    }


    /// <summary>
    /// Tracks which registered instances the registry releases.
    /// </summary>
    public void Dispose() => DisposeCount++;
}

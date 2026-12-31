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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Types;
using ImageGlass.Lib.Tests.Common.Photoing;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class SKImageRefTests
{
    /// <summary>
    /// Missing and externally disposed images cannot be leased.
    /// </summary>
    [Fact]
    public void Acquire_RejectsUnavailableImages()
    {
        var empty = new SKImageRef(null);
        empty.KeepAlive();
        empty.RequestDispose();
        Assert.Null(empty.Acquire());

        var image = PhotoTestFiles.Image();
        var owner = new SKImageRef(image);
        image.Dispose();
        Assert.Null(owner.Acquire());
        owner.RequestDispose();
        Assert.Null(owner.Image);
    }


    /// <summary>
    /// Multiple owners and leases keep one image alive until the final release.
    /// </summary>
    [Fact]
    public void SharedOwners_ReleaseIndependently()
    {
        using var image = PhotoTestFiles.Image();
        SKImageRef? source = null;
        SKImageRef? render = null;
        SKImageRef.Set(ref source, image);
        SKImageRef.Set(ref render, image, source);
        Assert.Same(source, render);
        SKImageRef.Set(ref render, image);
        SKImageRef.Set(ref source, null);
        Assert.Null(source);
        using var first = render!.Acquire();
        using var last = render.Acquire();
        Assert.NotNull(first);
        Assert.NotNull(last);
        Assert.Same(image, first.Image);

        SKImageRef.Set(ref render, null);
        first.Dispose();
        first.Dispose();
        Assert.False(last.Image.IsDisposed());
        last.Dispose();
        Assert.True(image.IsDisposed());
    }


    /// <summary>
    /// Repeated owner cleanup must never release an outstanding lease.
    /// </summary>
    [Fact]
    public void RequestDispose_TwiceDoesNotConsumeLease()
    {
        using var image = PhotoTestFiles.Image();
        var owner = new SKImageRef(image);
        using var lease = owner.Acquire();
        Assert.NotNull(lease);
        owner.RequestDispose();
        owner.RequestDispose();
        Assert.False(lease.Image.IsDisposed());
        lease.Dispose();
        Assert.True(image.IsDisposed());
        Assert.Null(owner.Image);
        Assert.Null(owner.Acquire());
    }


    /// <summary>
    /// Concurrent owner and lease releases must leave the last active lease usable.
    /// </summary>
    [Fact]
    public void Release_ConcurrentOwnersAndLeasesKeepFinalLeaseAlive()
    {
        using var image = PhotoTestFiles.Image();
        var owner = new SKImageRef(image);
        using var last = owner.Acquire();
        Assert.NotNull(last);

        Parallel.For(0, 64, _ =>
        {
            owner.KeepAlive();
            using var lease = owner.Acquire();
            Assert.NotNull(lease);
            owner.RequestDispose();
            Assert.False(lease.Image.IsDisposed());
        });

        owner.RequestDispose();
        Assert.False(last.Image.IsDisposed());
        last.Dispose();
        Assert.True(image.IsDisposed());
    }


    /// <summary>
    /// Clearing an already empty slot must discard its stale wrapper.
    /// </summary>
    [Fact]
    public void Set_ClearsEmptyReference()
    {
        SKImageRef? current = new(null);
        SKImageRef.Set(ref current, null);
        Assert.Null(current);
    }


    /// <summary>
    /// Replacing an image releases the old owner without borrowing an unrelated image.
    /// </summary>
    [Fact]
    public void Set_ReplacesWithoutSharingMismatchedSource()
    {
        using var first = PhotoTestFiles.Image();
        using var second = PhotoTestFiles.Image();
        SKImageRef? current = new(first);
        var old = current;
        using (var lease = old.Acquire())
        {
            SKImageRef.Set(ref current, second, old);
            Assert.NotSame(old, current);
            Assert.Same(second, current!.Image);
            Assert.False(first.IsDisposed());
        }

        Assert.True(first.IsDisposed());
        SKImageRef.Set(ref current, null);
        Assert.True(second.IsDisposed());
        Assert.Null(current);
    }
}

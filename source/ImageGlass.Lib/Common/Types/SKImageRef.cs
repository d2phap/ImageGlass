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
using SkiaSharp;
using System;
using System.Threading;

namespace ImageGlass.Common.Types;

public sealed class SKImageRef
{
    private SKImage? _image;
    private readonly Lock _gate = new();
    private int _owners;
    private int _leases;

    /// <summary>
    /// Gets the referenced image instance.
    /// </summary>
    public SKImage? Image => Volatile.Read(ref _image);


    /// <summary>
    /// Initializes a new instance of <see cref="SKImageRef"/> with an optional image.
    /// </summary>
    /// <param name="image">The image to reference.</param>
    public SKImageRef(SKImage? image)
    {
        _image = image;
        _owners = image is null ? 0 : 1;
    }


    /// <summary>
    /// Adds an owner reference to keep the image alive.
    /// </summary>
    public void KeepAlive()
    {
        lock (_gate)
        {
            if (_image is not null) _owners++;
        }
    }


    /// <summary>
    /// Acquires a lease for the image and increments the reference count.
    /// </summary>
    /// <returns>An <see cref="ImageLease"/> that must be disposed, or <see langword="null"/>.</returns>
    public ImageLease? Acquire()
    {
        lock (_gate)
        {
            if (_image.IsDisposed()) return null;

            _leases++;
            return new ImageLease(this, _image);
        }
    }


    /// <summary>
    /// Requests disposal once the reference count reaches zero.
    /// </summary>
    public void RequestDispose() => Release(isLease: false);


    /// <summary>
    /// Owner cleanup must never consume a render lease.
    /// </summary>
    private void Release(bool isLease)
    {
        SKImage? image;
        lock (_gate)
        {
            ref var count = ref (isLease ? ref _leases : ref _owners);
            if (count == 0) return;
            count--;
            if (_owners != 0 || _leases != 0) return;

            image = _image;
            _image = null;
        }

        image?.Dispose();
    }


    public sealed class ImageLease : IDisposable
    {
        private SKImageRef? _owner;
        public SKImage Image { get; }


        /// <summary>
        /// Initializes a new instance of <see cref="ImageLease"/>.
        /// </summary>
        /// <param name="owner">The owning <see cref="SKImageRef"/>.</param>
        /// <param name="image">The leased image.</param>
        public ImageLease(SKImageRef owner, SKImage image)
        {
            _owner = owner;
            Image = image;
        }


        /// <summary>
        /// Releases the lease and decrements the reference count.
        /// </summary>
        public void Dispose()
        {
            // Swap the owner to prevent double-release.
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Release(isLease: true);
        }
    }



    /// <summary>
    /// Assigns a new image reference, optionally sharing an existing reference.
    /// </summary>
    /// <param name="srcImg">The field to update.</param>
    /// <param name="newImg">The new image.</param>
    /// <param name="shareFrom">An existing <see cref="SKImageRef"/> to share if it matches.</param>
    public static void Set(ref SKImageRef? srcImg, SKImage? newImg, SKImageRef? shareFrom = null)
    {
        // Avoid unnecessary work when the same image is already assigned.
        if (newImg is not null && ReferenceEquals(srcImg?.Image, newImg)) return;

        // Dispose the existing reference if needed.
        srcImg?.RequestDispose();

        // Clear the field when no image is provided.
        if (newImg is null)
        {
            srcImg = null;
            return;
        }

        // Reuse a matching shared reference.
        if (shareFrom is not null && ReferenceEquals(shareFrom.Image, newImg))
        {
            shareFrom.KeepAlive();
            srcImg = shareFrom;
            return;
        }

        // Create a new reference for the image.
        srcImg = new SKImageRef(newImg);
    }

}




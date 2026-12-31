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
using ImageGlass.Common.Types;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class ReactiveTests
{
    /// <summary>
    /// Only the caller that changes the state wins a concurrent transition.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterlockedBool_ReportsOneTransition(bool initial)
    {
        var flag = new InterlockedBool(initial);
        Assert.False(flag.Set(initial));
        var changed = 0;
        Parallel.For(0, 64, _ =>
        {
            if (flag.Set(!initial)) Interlocked.Increment(ref changed);
        });

        Assert.Equal(1, changed);
        Assert.Equal(!initial, flag.Value);
        Assert.Equal(!initial, (bool)flag);
        Assert.Equal((!initial).GetHashCode(), flag.GetHashCode());
        Assert.Equal((!initial).ToString(), flag.ToString());
        Assert.Equal(initial, flag.SetTrue());
        Assert.True(flag.SetFalse());
        Assert.False(default(InterlockedBool).Value);
    }


    /// <summary>
    /// Removing a duplicate subscription once leaves one callback with both values.
    /// </summary>
    [Fact]
    public void PropertyChanged_TracksSubscriptionsAndPayload()
    {
        var model = new PhReactive();
        var changes = new List<ReactiveEventArgs>();
        PropertyChangedEventHandler handler = (sender, args) =>
        {
            Assert.Same(model, sender);
            changes.Add(Assert.IsType<ReactiveEventArgs>(args));
        };
        model.PropertyChanged += handler;
        model.PropertyChanged += handler;
        model.PropertyChanged -= handler;
        Assert.True(model.OnPropertyChanged(0, 1, "Index"));
        var change = Assert.Single(changes);
        Assert.Equal("Index", change.PropertyName);
        Assert.True(change.HasValues);
        Assert.Equal(1, change.OldValue);
        Assert.Equal(0, change.Value);
        change.OldValue = null;
        Assert.False(change.HasValues);

        model.CleanUpPropertyChangedEvents();
        model.OnPropertyChanged();
        Assert.Single(changes);
        model.PropertyChanged += handler;
        model.OnPropertyChanged();
        Assert.Equal(nameof(PropertyChanged_TracksSubscriptionsAndPayload), changes[1].PropertyName);
        Assert.False(changes[1].HasValues);
    }


    /// <summary>
    /// Inner scopes must not re-enable an outer suspension.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNoReactive_RestoresPreviousState(bool suspended)
    {
        var model = new PhReactive { SuspendReactivity = suspended };
        var calls = 0;
        model.PropertyChanged += (_, _) => calls++;
        model.WithNoReactive(() =>
        {
            model.WithNoReactive(() => Assert.False(model.OnPropertyChanged()));
            Assert.False(model.OnPropertyChanged());
        });

        Assert.Equal(0, calls);
        Assert.Equal(!suspended, model.OnPropertyChanged());
        Assert.Equal(suspended ? 0 : 1, calls);
    }


    /// <summary>
    /// A failed update cannot mute future notifications.
    /// </summary>
    [Fact]
    public void WithNoReactive_RestoresNotificationsAfterException()
    {
        var model = new PhReactive();
        var error = new ValidationException("Invalid size");
        Assert.Same(error, Assert.Throws<ValidationException>(() => model.WithNoReactive(() => throw error)));
        Assert.Equal("Invalid size", error.ToString());
        Assert.True(model.OnPropertyChanged());
    }


    /// <summary>
    /// A reentrant callback must release resources only once and detach listeners.
    /// </summary>
    [Fact]
    public void Dispose_ReentrantCleanupRunsOnce()
    {
        var model = new DisposableModel();
        var calls = 0;
        model.PropertyChanged += (_, _) => calls++;
        model.OnPropertyChanged();
        model.Dispose();
        model.Dispose();
        model.OnPropertyChanged();

        Assert.True(model.IsDisposed);
        Assert.Equal(1, model.Cleanups);
        Assert.Equal(1, calls);
    }


    /// <summary>
    /// Cleanup errors must propagate without retaining event handlers or retrying teardown.
    /// </summary>
    [Fact]
    public void Dispose_ClearsHandlersAfterFailure()
    {
        var model = new FailingModel();
        var calls = 0;
        model.PropertyChanged += (_, _) => calls++;
        Assert.Throws<InvalidOperationException>(model.Dispose);
        model.OnPropertyChanged();
        model.Dispose();
        Assert.True(model.IsDisposed);
        Assert.Equal(0, calls);
    }


    private sealed class FailingModel : PhDisposable
    {
        /// <summary>
        /// Simulate a failing managed resource.
        /// </summary>
        protected override void OnDisposing() => throw new InvalidOperationException();
    }


    private sealed class DisposableModel : PhDisposable
    {
        public int Cleanups { get; private set; }


        /// <summary>
        /// Simulate a dependent resource disposing its owner.
        /// </summary>
        protected override void OnDisposing()
        {
            if (++Cleanups == 1) Dispose();
        }
    }
}

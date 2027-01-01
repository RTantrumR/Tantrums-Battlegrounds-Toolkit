using System;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A page that glides to where a notched mouse wheel sends it, over the distance the wheel always had, as
    /// hsbg.cards does (its components/WheelGlide.tsx: the same spring and the same time). A trackpad, the scroll bar
    /// and a box inside the page with its own scroll are left alone. <see cref="Stop"/> on any press or key, so a
    /// scroll the page makes itself is never fought.
    /// </summary>
    internal sealed class GlideScroller : ScrollViewer
    {
        private const double SettleMs = 170;
        private const double Notch = 48;            // what a ScrollViewer moves by for one notch

        private bool _gliding;
        private double _at, _to, _speed;            // where the page is, where it goes, px per ms
        private TimeSpan _last;

        public GlideScroller()
        {
            Unloaded += (s, e) => Stop();
            IsVisibleChanged += (s, e) => { if (!IsVisible) Stop(); };
        }

        public void Stop()
        {
            if (_gliding) CompositionTarget.Rendering -= Step;
            _gliding = false;
            _speed = 0;
        }

        // Reached only by a wheel no box inside the page has taken.
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            if (e.Delta == 0 || e.Delta % 120 != 0 || !System.Windows.SystemParameters.ClientAreaAnimation)
            {
                Stop();
                base.OnMouseWheel(e);
                return;
            }
            e.Handled = true;
            if (!_gliding)
            {
                _at = _to = VerticalOffset;
                _last = TimeSpan.Zero;
                _gliding = true;
                CompositionTarget.Rendering += Step;
            }
            _to = Math.Max(0, Math.Min(ScrollableHeight, _to - e.Delta / 120.0 * Notch));
        }

        private void Step(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == _last) return;               // the same frame again
            // The page moved by itself (something above grew): the glide moves with it.
            double drift = VerticalOffset - _at;
            if (Math.Abs(drift) > 1) { _at += drift; _to += drift; }
            // A critically damped spring: no jump at the start, no overshoot at the end.
            double dt = _last == TimeSpan.Zero ? 1000.0 / 60 : Math.Min((now - _last).TotalMilliseconds, 50);
            _last = now;
            double w = 2 / SettleMs, gap = _at - _to, pull = (_speed + w * gap) * dt, fade = Math.Exp(-w * dt);
            _speed = (_speed - w * pull) * fade;
            _at = _to + (gap + pull) * fade;
            bool done = Math.Abs(_at - _to) < 0.5;
            if (done) _at = _to;
            ScrollToVerticalOffset(_at);
            if (done) Stop();
        }
    }
}

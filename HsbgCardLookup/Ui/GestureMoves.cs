using System;
using System.Windows.Threading;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>A drag or resize gesture's mouse moves, as its low-level hook sees them. On Windows each move
    /// runs at once, as it always did. Under Wine every hook call is a round trip to the Wine server and every
    /// changed frame of the overlay goes through Wine's software path, so there the moves are folded into one
    /// per frame: the move handlers read the cursor themselves, so the last one is all that counts.
    /// The hook calls <see cref="Flush"/> on the button's release, before it ends the gesture.</summary>
    internal sealed class GestureMoves
    {
        private Action _pending;

        public void Moved(Action move)
        {
            if (!Wine.Running) { move(); return; }
            bool queued = _pending != null;
            _pending = move;
            // The hook runs on the UI thread that installed it, so this is the UI's dispatcher.
            if (!queued) Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Flush));
        }

        public void Flush()
        {
            var move = _pending;
            _pending = null;
            move?.Invoke();
        }
    }
}

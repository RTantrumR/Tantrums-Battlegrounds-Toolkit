using System;
using System.Windows.Threading;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    internal sealed class GestureMoves
    {
        private Action _pending;

        public void Moved(Action move)
        {
            if (!Wine.Running) { move(); return; }
            bool queued = _pending != null;
            _pending = move;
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

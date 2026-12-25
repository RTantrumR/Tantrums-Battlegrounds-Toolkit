using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace HsbgCardLookup.Ui
{
    // Where each page stands: a tab, or a sub-tab, left and come back to is where it was scrolled to, as long as the
    // window lives (closed, everything starts at the top again). A page is built anew each time it shows, and some fill
    // in after that (the mods list, live pictures), so a place is gone back to as the page grows, until it is reached
    // or the player scrolls.
    public partial class SettingsWindow
    {
        private readonly Dictionary<string, double> _places = new Dictionary<string, double>();
        private GlideScroller _pageScroll;      // the page on screen
        private string _pageKey;                // its name in _places; null while a search is on
        private double _placeWanted = -1;       // the place still to be gone back to, -1 = none
        private FrameworkElement _rowWanted;    // the row to stand at the top, until the player scrolls

        private string PageKey()
        {
            return _term.Length > 0 || _currentPage == null ? null : PageName();       // a search goes to its first hit by itself
        }

        // The open page's name, its sub-tab included.
        private string PageName()
        {
            if (_currentPage == null) return "";
            return _currentPage.Method.Name + SubTab(_currentPage);
        }

        // The page on screen is about to go.
        private void KeepPlace()
        {
            if (_pageScroll != null && _pageKey != null) _places[_pageKey] = _placeWanted >= 0 ? _placeWanted : _pageScroll.VerticalOffset;
            _placeWanted = -1; _rowWanted = null;
        }

        // The page just built: back to where it stood.
        private void TakePlace(GlideScroller page)
        {
            if (_pageScroll == null)
            {
                // Any press or key in the window, the side menu and the search field included.
                PreviewMouseDown += (s, e) => _pageScroll.Stop();
                PreviewKeyDown += (s, e) => _pageScroll.Stop();
            }
            _pageScroll = page;
            _pageKey = PageKey();
            double place;
            if (_pageKey != null && _places.TryGetValue(_pageKey, out place) && place > 0) _placeWanted = place;
            page.ScrollChanged += (s, e) =>
            {
                if (ReferenceEquals(page, _pageScroll)) PinPicture();
                if (!ReferenceEquals(page, _pageScroll) || (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)) return;
                if (_rowWanted != null) ScrollNearTop(_rowWanted, 66);      // the headings over the notes in view too
                else if (_placeWanted >= 0)
                {
                    page.ScrollToVerticalOffset(_placeWanted);
                    if (page.ScrollableHeight >= _placeWanted) _placeWanted = -1;
                }
            };
            // From here on the player's own scrolling counts.
            Action free = () => { if (ReferenceEquals(page, _pageScroll)) FreePlace(); };
            page.PreviewMouseWheel += (s, e) => { _foldHolds = false; free(); };
            page.PreviewMouseDown += (s, e) => { _foldHolds = false; free(); };
            page.PreviewKeyDown += (s, e) => free();
        }

        private void FreePlace() { _placeWanted = -1; _rowWanted = null; }
    }
}

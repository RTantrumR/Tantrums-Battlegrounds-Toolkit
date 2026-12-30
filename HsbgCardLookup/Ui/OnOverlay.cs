using System.Windows;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Says which panel an element on the overlay belongs to, by the panel's id (<see cref="PanelScreens"/>): what the viewers of a stream get
    /// a picture of while that panel is on for them too (Game\StreamView.cs). Everything a panel puts on the overlay is named where it joins
    /// it, a card shown beside a list as well; what is not named the viewers never see. Not to be named: the player's own controls, and
    /// what holds a name or a rating (the sidebar, the marks by the portraits, the session box), which is drawn for the viewers apart.
    /// </summary>
    internal static class OnOverlay
    {
        /// <summary>The card previews, which have no switch for the viewers: they get them whenever they show.</summary>
        public const string Previews = "previews";
        /// <summary>A match's final board, beside the session box.</summary>
        public const string SessionBoard = "session board";

        private static readonly DependencyProperty PanelProperty = DependencyProperty.RegisterAttached("Panel", typeof(string), typeof(OnOverlay));

        public static string PanelOf(DependencyObject el) => (string)el.GetValue(PanelProperty);
        public static T Of<T>(string panel, T el) where T : DependencyObject { el.SetValue(PanelProperty, panel); return el; }
    }
}

using System;
using System.Windows;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Whether a card the game shows large lies over a spot of the board: a hovered card's big card with its keyword boxes
    /// and enchantment banner (a Dark Gift hangs there), a hand card lifted by the mouse, a card being dragged, a Discover.
    /// The overlay lies over all the game draws, so what we pin on the board has to make room for them.
    ///
    /// All in 1080p units, x from the board's middle, y from the top. The big card stands beside the hovered card, on a side
    /// the game picks by the card's kind and place (the client's BigCard.DisplayCardInPlayWithBones); the measures are from
    /// 1920x1080 frames. Where it could be either way the answer is yes: making room for nothing does no harm.
    /// </summary>
    internal sealed class GameCardOver
    {
        // From the hovered card's middle: the big card on its right (mirrored on its left), its keyword boxes on the far side.
        private const double Near = 105, Far = 430, Words = 260, Up = 255, Down = 215;
        private const double BannerHead = 35, PerEnchantment = 75;
        private const double ShopRow = 390, OurRow = 600, Slot = 140;
        // A lifted hand card with its keyword boxes, and a dragged card, from the mouse.
        private const double HandLeft = 275, HandRight = 395, HandUp = 485, HeldX = 140, HeldY = 190;

        private const int TypeMinion = 4, TypeHeroPower = 10, TypeButton = 12, TypeBuddy = 24, TypeLocation = 39, TypeQuestReward = 40,
            TypeTavernSpell = 42, TypeAnomaly = 43, TypeTrinket = 44;
        private const int ZonePlay = 1, ZoneHand = 3, ZoneSecret = 7, TagExhausted = 43, TagScriptData6 = 2921;

        private int _entity;
        private Rect _card;

        /// <param name="mouse">where the mouse is</param>
        public bool Covers(Rect spot, IGameState game, CardsOver now, Point mouse)
        {
            if (now.Choosing) return true;
            if (now.Dragging) return new Rect(mouse.X - HeldX, mouse.Y - HeldY, 2 * HeldX, 2 * HeldY).IntersectsWith(spot);
            int id = now.BigCard != 0 ? now.BigCard : now.Hovered;
            var e = id == 0 ? null : game.Entity(id);
            if (e == null) { _entity = 0; return false; }
            // Worked out once, as the mouse comes onto the card: it may wander there, the big card stays.
            if (id != _entity) { _entity = id; _card = Place(e, game, mouse); }
            return (now.BigCard != 0 || e.GetTag(Tags.ZONE) == ZoneHand) && _card.IntersectsWith(spot);
        }

        private static Rect Place(IGameEntity e, IGameState game, Point mouse)
        {
            int zone = e.GetTag(Tags.ZONE), type = e.GetTag(Tags.CARDTYPE), owner = e.GetTag(Tags.CONTROLLER);
            if (zone == ZoneHand) return new Rect(new Point(mouse.X - HandLeft, mouse.Y - HandUp), new Point(mouse.X + HandRight, 1080));
            double x = mouse.X, y = mouse.Y;
            bool right, left;
            if (zone == ZoneSecret) { right = true; left = false; }                 // the Deity coin's own card
            else if (type == TypeMinion || type == TypeTavernSpell || type == TypeLocation)
            {
                int place = e.GetTag(Tags.ZONE_POSITION), count = 0;
                foreach (var o in game.Entities())
                {
                    int t = o.GetTag(Tags.CARDTYPE);
                    if ((t == TypeMinion || t == TypeTavernSpell || t == TypeLocation) && o.GetTag(Tags.ZONE) == ZonePlay && o.GetTag(Tags.CONTROLLER) == owner) count++;
                }
                if (zone == ZonePlay && place > 0)
                {
                    x = (place - (count + 1) / 2.0) * Slot;
                    y = owner == game.PlayerId ? OurRow : ShopRow;
                }
                // Left of the row's middle it stands on the right; from the middle on, on the left.
                right = x < -0.5 * Slot - 1; left = !right;
            }
            else
            {
                bool used = e.GetTag(TagExhausted) != 0;
                right = type == TypeHeroPower ? !used : type == TypeButton ? used : type == TypeTrinket ? e.GetTag(TagScriptData6) != 3
                    : type == TypeQuestReward || type != TypeAnomaly && type != TypeBuddy && x < 0;
                left = !right;
            }
            double down = Down;
            int gifts = type == TypeMinion ? Math.Min(8, game.EnchantmentsOf(e.Id).Count) : 0;
            if (gifts > 0) down += BannerHead + PerEnchantment * gifts;
            return new Rect(new Point(left ? x - Far - Words : x + Near, y - Up), new Point(left ? x - Near : x + Far + Words, y + down));
        }
    }
}

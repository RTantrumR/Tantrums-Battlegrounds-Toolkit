namespace HsbgCardLookup.Sim
{
    /// <summary>What the card data says about a card, as a fight needs it (reborn and summons start from this).</summary>
    public sealed class SimCard
    {
        public string Id;
        public string Name;
        public int Attack, Health, Tier;
        public ulong Keywords;          // the card's own keywords, as bits of the keyword registry
        public bool Golden;
        /// <summary>The card has text the engine does not act on yet: a fight it is in is approximate.</summary>
        public bool Unmodelled;
    }

    /// <summary>One minion during a fight. A struct: a board is an array of these, copied whole for every run.</summary>
    public struct Minion
    {
        public int Uid;                 // unique within one fight run
        public int Card;                // index into Fight.Cards
        public int Attack, Health;
        public int Tier;                // tavern tier, for the hero damage
        public ulong Keywords;          // bits of the keyword registry
        public int Shields;             // Divine Shield charges
        /// <summary>The attack cursor has passed it this cycle: it waits for the next wrap.</summary>
        public bool Passed;
        public bool Destroyed;          // killed outright (poison), whatever its health
        public bool Dead => Health <= 0 || Destroyed;
        public bool Has(ulong bit) => (Keywords & bit) != 0;
    }

    /// <summary>One hit about to land on a minion; rules may change the amount before it is applied.</summary>
    public struct Damage
    {
        public int Amount;
        /// <summary>The minion takes this as the target of an attack (not as the attacker hitting back).</summary>
        public bool Defending;
        public int SourceSide, SourceIndex;
    }
}

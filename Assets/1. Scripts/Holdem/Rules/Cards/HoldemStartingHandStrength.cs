namespace Poker.Foundation
{
    /// <summary>Preflop strength against three uniformly random hands that play through the river.</summary>
    public static class HoldemStartingHandStrength
    {
        // Mean pot share in basis points from 150,000 simulated deals per hand, with ties split.
        // Ranks descend from ace to two. Suited hands are above the diagonal.
        private static readonly ushort[,] Equity =
        {
                // A     K     Q     J     T     9     8     7     6     5     4     3     2
            { 6385, 4162, 3979, 3851, 3714, 3435, 3350, 3231, 3127, 3188, 3105, 3021, 2930 }, // A
            { 3851, 5847, 3790, 3661, 3570, 3282, 3080, 3008, 2909, 2837, 2735, 2690, 2625 }, // K
            { 3687, 3519, 5364, 3565, 3460, 3186, 2961, 2767, 2676, 2611, 2560, 2496, 2422 }, // Q
            { 3520, 3381, 3242, 4932, 3398, 3133, 2917, 2724, 2536, 2473, 2397, 2333, 2265 }, // J
            { 3415, 3226, 3151, 3076, 4534, 3095, 2899, 2684, 2504, 2321, 2275, 2223, 2150 }, // T
            { 3095, 2951, 2828, 2781, 2774, 4139, 2835, 2646, 2464, 2300, 2134, 2097, 2028 }, // 9
            { 2998, 2719, 2587, 2556, 2544, 2508, 3772, 2658, 2504, 2326, 2141, 1974, 1935 }, // 8
            { 2866, 2628, 2375, 2318, 2298, 2319, 2307, 3452, 2521, 2337, 2175, 2006, 1847 }, // 7
            { 2770, 2512, 2319, 2127, 2132, 2123, 2104, 2134, 3155, 2366, 2211, 2045, 1870 }, // 6
            { 2817, 2440, 2225, 2067, 1944, 1901, 1935, 1971, 1996, 2906, 2282, 2135, 1955 }, // 5
            { 2722, 2360, 2152, 1990, 1863, 1721, 1753, 1799, 1832, 1907, 2635, 2031, 1894 }, // 4
            { 2637, 2285, 2087, 1916, 1798, 1657, 1575, 1596, 1642, 1729, 1633, 2391, 1798 }, // 3
            { 2532, 2208, 2019, 1858, 1735, 1619, 1518, 1419, 1459, 1546, 1470, 1396, 2179 }, // 2
        };

        public static int Stars(Card first, Card second) => FourPlayerEquity(first, second) switch
        {
            >= 4000 => 5,
            >= 3100 => 4,
            >= 2500 => 3,
            >= 2100 => 2,
            >= 1700 => 1,
            _ => 0
        };

        /// <summary>Expected share of the pot against three random opponents, expressed in basis points.</summary>
        public static int FourPlayerEquity(Card first, Card second)
        {
            int one = (int)Rank.Ace - (int)first.Rank;
            int two = (int)Rank.Ace - (int)second.Rank;
            int high = System.Math.Min(one, two);
            int low = System.Math.Max(one, two);
            return first.Suit == second.Suit ? Equity[high, low] : Equity[low, high];
        }
    }
}

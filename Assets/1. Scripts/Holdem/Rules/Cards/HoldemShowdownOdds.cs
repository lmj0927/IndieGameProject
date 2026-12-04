using System;
using System.Collections.Generic;

namespace Poker.Foundation
{
    /// <summary>Main-pot win share based only on public cards. A tied runout divides its share.</summary>
    public static class HoldemShowdownOdds
    {
        private const int SampledRunouts = 1536;

        public static double[] Calculate(IReadOnlyList<Card> shownBoard, IReadOnlyList<Card[]> publicHands)
        {
            if (shownBoard.Count > 5) throw new ArgumentOutOfRangeException(nameof(shownBoard));
            if (publicHands.Count < 2 || publicHands.Count > 4) throw new ArgumentOutOfRangeException(nameof(publicHands));

            ulong known = 0;
            var board = new Card[5];
            for (int i = 0; i < shownBoard.Count; i++) AddKnown(board[i] = shownBoard[i]);
            foreach (var hand in publicHands)
            {
                if (hand == null || hand.Length != 2) throw new ArgumentException("Each public hand needs two cards.");
                foreach (var card in hand) AddKnown(card);
            }

            var unseen = new List<Card>(Card.DeckSize);
            for (int id = 0; id < Card.DeckSize; id++)
                if ((known & (1UL << id)) == 0) unseen.Add(Card.FromId(id));
            var remaining = unseen.ToArray();
            var shares = new double[publicHands.Count];
            int trials = 0, shown = shownBoard.Count;
            if (shown == 5) CountRunout();
            else if (shown == 4)
            {
                foreach (var river in remaining)
                {
                    board[4] = river;
                    CountRunout();
                }
            }
            else if (shown == 3)
            {
                for (int turn = 0; turn < remaining.Length - 1; turn++)
                for (int river = turn + 1; river < remaining.Length; river++)
                {
                    board[3] = remaining[turn];
                    board[4] = remaining[river];
                    CountRunout();
                }
            }
            else
            {
                // The seed depends only on the same public cards seen by every player.
                var random = new Random(unchecked((int)(known ^ (known >> 32))));
                for (int trial = 0; trial < SampledRunouts; trial++)
                {
                    for (int i = 0; i < 5 - shown; i++)
                    {
                        int chosen = random.Next(i, remaining.Length);
                        (remaining[i], remaining[chosen]) = (remaining[chosen], remaining[i]);
                        board[shown + i] = remaining[i];
                    }
                    CountRunout();
                }
            }

            for (int i = 0; i < shares.Length; i++) shares[i] /= trials;
            return shares;

            void CountRunout()
            {
                HandValue best = default;
                int mask = 0, tied = 0;
                for (int i = 0; i < publicHands.Count; i++)
                {
                    HandValue value = HoldemBestHand.EvaluateValue(board, publicHands[i]);
                    int comparison = best.IsValid ? value.CompareTo(best) : 1;
                    if (comparison < 0) continue;
                    if (comparison > 0)
                    {
                        best = value;
                        mask = tied = 0;
                    }
                    mask |= 1 << i;
                    tied++;
                }
                double share = 1.0 / tied;
                for (int i = 0; i < shares.Length; i++)
                    if ((mask & (1 << i)) != 0) shares[i] += share;
                trials++;
            }

            void AddKnown(Card card)
            {
                if (!card.IsValid || (known & (1UL << card.Id)) != 0)
                    throw new ArgumentException("Showdown cards must be valid and distinct.");
                known |= 1UL << card.Id;
            }
        }
    }
}

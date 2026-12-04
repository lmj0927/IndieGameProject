using System.Linq;
using NUnit.Framework;

namespace Poker.Foundation.Tests
{
    public sealed class HoldemShowdownOddsTests
    {
        [Test]
        public void ExactRiverCanOnlyTieWhenTheBestFiveTie()
        {
            var board = new[] { S(Rank.Ace), S(Rank.King), S(Rank.Queen), S(Rank.Jack), S(Rank.Ten) };
            var hands = new[] { new[] { D(Rank.Ace), D(Rank.King) }, new[] { D(Rank.Two), D(Rank.Three) },
                new[] { D(Rank.Four), D(Rank.Five) }, new[] { D(Rank.Six), D(Rank.Seven) } };
            Assert.That(HoldemShowdownOdds.Calculate(board, hands), Is.EqualTo(new[] { .25, .25, .25, .25 }));
        }

        [Test]
        public void ExactTurnUsesOnlyUnseenRiverCards()
        {
            var board = new[] { S(Rank.Ace), S(Rank.King), S(Rank.Queen), S(Rank.Jack) };
            var hands = new[] { new[] { S(Rank.Ten), D(Rank.King) }, new[] { D(Rank.Two), D(Rank.Three) } };
            Assert.That(HoldemShowdownOdds.Calculate(board, hands), Is.EqualTo(new[] { 1.0, 0.0 }));
        }

        [Test]
        public void SampledOddsStayTheSameWhenSeatOrderChanges()
        {
            var hands = new[] { new[] { S(Rank.Ace), D(Rank.Ace) }, new[] { S(Rank.Two), D(Rank.Seven) } };
            var baseline = HoldemShowdownOdds.Calculate(System.Array.Empty<Card>(), hands);
            var reversed = HoldemShowdownOdds.Calculate(System.Array.Empty<Card>(), hands.Reverse().ToArray());
            Assert.That(baseline.Sum(), Is.EqualTo(1.0).Within(.000001));
            Assert.That(reversed, Is.EqualTo(baseline.Reverse().ToArray()));
        }

        private static Card S(Rank rank) => new Card(rank, Suit.Spades);
        private static Card D(Rank rank) => new Card(rank, Suit.Diamonds);
    }
}

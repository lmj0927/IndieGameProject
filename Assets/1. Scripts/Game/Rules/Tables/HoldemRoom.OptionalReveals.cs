using System;
using Poker.Foundation;

namespace Poker.Application
{
    public sealed partial class HoldemRoom
    {
        private Guid optionalRevealHand;
        private Card[] rabbitCards;
        // A negative entry preserves the position of a card the player chose to keep hidden.
        private int[][] foldedCards;

        public HoldemRoomError RevealRabbit(Guid connection, Guid handId)
        {
            lock (gate)
            {
                var error = FindConnected(connection, out _);
                if (error != HoldemRoomError.None) return error;
                if (session.CurrentHandId != handId) return HoldemRoomError.CoreRejected;
                if (session.RabbitCardCount == 0) return HoldemRoomError.CoreRejected;
                StartOptionalReveals(handId);
                if (rabbitCards != null) return HoldemRoomError.None;
                rabbitCards = session.ReadRabbitCards(handId);
                revision++;
                return HoldemRoomError.None;
            }
        }

        public HoldemRoomError RevealFoldedCards(Guid connection, Guid handId, int sides)
        {
            lock (gate)
            {
                var error = FindConnected(connection, out var member);
                if (error != HoldemRoomError.None) return error;
                var game = ReadGameSnapshot(member);
                if (game?.HandId != handId || game.Result == null || sides < 1 || sides > 3 || game.OwnCardCount != 2)
                    return HoldemRoomError.CoreRejected;
                var own = game.GetSeatAt(member.Seat.Value - 1);
                if (own.Status != HoldemSeatStatus.Folded) return HoldemRoomError.CoreRejected;
                StartOptionalReveals(handId);
                int index = member.Seat.Value - 1;
                var prior = foldedCards[index];
                int mask = sides;
                if (prior != null) mask |= (prior[0] >= 0 ? 1 : 0) | (prior[1] >= 0 ? 2 : 0);
                var shown = new[] { (mask & 1) != 0 ? game.GetOwnCard(0).Id : -1,
                    (mask & 2) != 0 ? game.GetOwnCard(1).Id : -1 };
                if (prior != null && prior[0] == shown[0] && prior[1] == shown[1]) return HoldemRoomError.None;
                foldedCards[index] = shown;
                revision++;
                return HoldemRoomError.None;
            }
        }

        private void StartOptionalReveals(Guid handId)
        {
            if (optionalRevealHand == handId) return;
            optionalRevealHand = handId;
            rabbitCards = null;
            foldedCards = new int[SeatCapacity][];
        }
    }
}

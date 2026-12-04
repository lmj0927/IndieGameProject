using System;
using Poker.Foundation;

namespace Poker.Application
{
    /// <summary>A practice observer sees only public table talk and newly exposed cards.</summary>
    public sealed class HoldemPracticeClues
    {
        private static readonly string[][] SuitWords =
        {
            new[] { "클로버", "클럽", "♣" }, new[] { "다이아", "♦" },
            new[] { "하트", "♥" }, new[] { "스페이드", "♠" }
        };
        private static readonly string[] Requests = { "한 장", "한장", "부탁", "주세요", "줘", "나왔으면" };
        private static readonly string[] Refusals = { "말고", "싫", "그만", "빼", "지겨", "필요 없", "필요없", "안 나", "안나" };
        private const int RankBits = 0x7ffc, SuitShift = 16;
        private readonly int[] mentioned = new int[5];
        private string handId;
        private long readThrough;
        private int boardCount;
        public int Suspect { get; private set; }
        public int Strength { get; private set; }

        public void Observe(string hand, int[] board, HoldemChatEntryPacket[] publicChat)
        {
            if (string.IsNullOrEmpty(hand) || board == null || publicChat == null) return;
            if (hand != handId || board.Length < boardCount)
            {
                handId = hand;
                boardCount = board.Length;
                readThrough = publicChat.Length == 0 ? -1 : publicChat[publicChat.Length - 1].sequence;
                Array.Clear(mentioned, 0, mentioned.Length);
                PassOnClue();
                return;
            }
            if (board.Length > boardCount)
            {
                PassOnClue();
                for (int seat = 1; seat < mentioned.Length; seat++)
                {
                    int ranks = mentioned[seat] & RankBits;
                    int suits = mentioned[seat] >> SuitShift;
                    if ((ranks | suits) == 0 || (ranks & (ranks - 1)) != 0 || (suits & (suits - 1)) != 0) continue;
                    int strength = (ranks == 0 ? 0 : 2) + (suits == 0 ? 0 : 1);
                    if (strength < Strength) continue;
                    for (int i = boardCount; i < board.Length; i++)
                    {
                        var card = Card.FromId(board[i]);
                        if (ranks != 0 && (ranks & (1 << (int)card.Rank)) == 0
                            || suits != 0 && (suits & (1 << (int)card.Suit)) == 0) continue;
                        // A specific rank is stronger than a suit match. Equal candidates stay ambiguous.
                        Suspect = strength > Strength ? seat : 0;
                        Strength = strength;
                        break;
                    }
                }
                Array.Clear(mentioned, 0, mentioned.Length);
                boardCount = board.Length;
            }
            foreach (var line in publicChat)
            {
                if (line.sequence <= readThrough) continue;
                readThrough = line.sequence;
                if (line.seat < 1 || line.seat >= mentioned.Length || string.IsNullOrEmpty(line.text)) continue;
                if (HoldemPracticeRequest.TryParse(line.text, out var rank, out var suit))
                {
                    if (rank.HasValue) mentioned[line.seat] |= 1 << (int)rank.Value;
                    if (suit.HasValue) mentioned[line.seat] |= 1 << (SuitShift + (int)suit.Value);
                    continue;
                }
                if (!Array.Exists(Requests, line.text.Contains) || Array.Exists(Refusals, line.text.Contains)) continue;
                for (int i = 0; i < SuitWords.Length; i++)
                    if (Array.Exists(SuitWords[i], line.text.Contains)) mentioned[line.seat] |= 1 << (SuitShift + i + 1);
            }
        }

        public void PassOnClue()
        {
            Suspect = 0;
            Strength = 0;
        }
    }
}

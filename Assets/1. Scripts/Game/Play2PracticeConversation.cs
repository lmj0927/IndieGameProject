using System;
using System.Collections.Generic;
using Poker.Application;
using Poker.Foundation;
using Poker.Transport;
using PokerCard = Poker.Foundation.Card;

// Local practice uses the same public conversation and private request receipt as a human seat.
internal sealed class Play2PracticeConversation
{
    private static readonly string[] Suits = { "클로버", "다이아", "하트", "스페이드" };
    private static readonly string[] Ranks =
        { "2", "3", "4", "5", "6", "7", "8", "9", "10", "잭", "퀸", "킹", "에이스" };
    private string handId;
    private int street = -1;
    private bool requestedThisStreet;
    private readonly HashSet<int> spokenSeats = new HashSet<int>();
    private readonly HoldemPracticeClues clues = new HoldemPracticeClues();
    private string lastTableLine;

    internal void Observe(HoldemRoomPacket view)
    {
        if (view.hasGame && view.hasChat) clues.Observe(view.game.handId, view.game.board, view.chat.entries);
    }

    internal bool TryAccuse(HoldemRoomPacket table, HoldemHostCommandBridge host, Guid connection,
        IRandomSource random)
    {
        int target = clues.Suspect;
        if (target == 0 || target == table.game.currentSeat
            || table.hasTurnAccusation && table.turnAccusation.handId == table.game.handId) return false;
        if (!host.TryCreateProjection(connection, out var own) || !own.game.canAccuseOnTurn) return false;
        var suspect = Array.Find(own.game.seats, s => s.seat == target);
        if (suspect == null || !suspect.dealtIn || suspect.status == (int)HoldemSeatStatus.Folded
            || suspect.status == (int)HoldemSeatStatus.Busted) return false;
        int strength = clues.Strength;
        clues.PassOnClue();
        if (random.NextInt(4) >= (strength >= 2 ? 3 : 1)) return false;
        return host.Dispatch(connection, new HoldemWireRequest {
            protocol = HoldemRoomPacketMapper.ProtocolVersion, type = "turn-accusation",
            id = Guid.NewGuid().ToString("N"), sessionId = own.sessionId, handId = own.game.handId,
            version = own.game.version, street = own.game.street, accusationTarget = target
        }).Response.accepted;
    }

    internal void BeforeBet(HoldemRoomPacket table, HoldemHostCommandBridge host, Guid connection,
        IRandomSource random)
    {
        var game = table.game;
        if (handId != game.handId || street != game.street)
        {
            handId = game.handId;
            street = game.street;
            requestedThisStreet = false;
            spokenSeats.Clear();
        }
        if (game.currentSeat <= 1 || spokenSeats.Count >= 2 || spokenSeats.Contains(game.currentSeat)) return;
        if (!host.TryCreateProjection(connection, out var own) || !own.hasChat || own.paused
            || !own.game.hasLegal || own.viewerSeat != own.game.currentSeat) return;

        var seat = Array.Find(own.game.seats, s => s.viewer);
        if (seat?.visibleCards == null || seat.visibleCards.Length != 2) return;
        bool moreCards = own.game.board.Length < 5 && street < (int)HoldemStreet.River;
        var window = own.ownUtterances;
        bool ask = !requestedThisStreet && moreCards && window != null && window.canSubmit
            && (window.unlimitedMessages || window.remaining > 0);
        string line = ask ? RequestTalk(seat, random)
            : !moreCards && spokenSeats.Count == 0 ? RiverTalk(own, random) : TableTalk(own.game, random);
        if (host.Dispatch(connection, new HoldemWireRequest {
            protocol = HoldemRoomPacketMapper.ProtocolVersion, type = "chat",
            id = Guid.NewGuid().ToString("N"), sessionId = own.sessionId, handId = handId,
            version = own.game.version, street = street, text = line, toDealer = ask,
            windowId = ask ? window.windowId : null
        }).Response.accepted)
        {
            spokenSeats.Add(game.currentSeat);
            requestedThisStreet |= ask;
            lastTableLine = line;
        }
    }

    private string TableTalk(HoldemGamePacket game, IRandomSource random)
    {
        string[] choices = game.legal.call
            ? new[] { $"그 {game.legal.callAmount}칩이면 다들 따라와?", "갑자기 조용해졌네. 다들 고민 중이야?", "혼자만 자신 있는 표정인데?" }
            : new[] { "이번엔 누가 먼저 올릴까?", "다들 한 번 더 보고 싶은 눈치네.", "방금 멈칫한 사람 나만 봤어?" };
        int index = random.NextInt(choices.Length);
        return choices[index] == lastTableLine ? choices[(index + 1) % choices.Length] : choices[index];
    }

    private static string RequestTalk(HoldemSeatPacket seat, IRandomSource random)
    {
        var card = PokerCard.FromId(random.NextInt(4) == 0
            ? random.NextInt(PokerCard.DeckSize) : seat.visibleCards[random.NextInt(2)]);
        string target = random.NextInt(2) == 0 ? Suits[(int)card.Suit - 1] : Ranks[(int)card.Rank - 2];
        return random.NextInt(3) switch
        {
            0 => $"{target} 한 장만 더 보고 싶은데.",
            1 => $"{target} 한 장만 나왔으면 좋겠다.",
            _ => $"딜러님, {target} 한 장만 부탁해요."
        };
    }

    private static string RiverTalk(HoldemRoomPacket own, IRandomSource random)
    {
        if (own.game.legal.call && random.NextInt(2) == 0)
            return $"여기서 {own.game.legal.callAmount}칩을 더 보자고?";
        var last = PokerCard.FromId(own.game.board[own.game.board.Length - 1]);
        return random.NextInt(2) == 0
            ? $"마지막 {Ranks[(int)last.Rank - 2]} 보고 표정 바뀐 사람?"
            : $"{Suits[(int)last.Suit - 1]} 기다리던 사람 있어?";
    }
}

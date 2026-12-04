using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Poker.Application;
using Poker.Llm;
using Poker.Online;
using Poker.Transport;

namespace Poker.Foundation.Tests
{
    public sealed class HoldemHostCommandBridgeTests
    {
        private HoldemHostCommandBridge bridge;
        private HoldemClientIdentity[] identities;
        private Guid[] connections;

        [SetUp]
        public void SetUp()
        { CreateRoom(2); }

        [Test]
        public void EscalatingRoomRejectsAnOlderFixedBettingClientBeforeBindingASeat()
        {
            var hostIdentity = new HoldemClientIdentity("방장");
            using (var social = new HoldemHostCommandBridge(hostIdentity,
                HoldemConfig.CreateSharedAnteFixed(100, 5, 5, HoldemAccusationMode.Disabled, new long[] { 5, 8 }, true),
                new SeatId(1), new StableRandom()))
            {
                Guid connection = Guid.NewGuid();
                var request = hostIdentity.AdmissionRequest(); request.supportsAnteProgression = false;
                Assert.That(social.Dispatch(connection, request).Response.error, Is.EqualTo("ClientUpgradeRequired"));
                Assert.That(social.TryGetBinding(connection, out _), Is.False);
                request = hostIdentity.AdmissionRequest();
                Assert.That(social.Dispatch(connection, request).Response.accepted, Is.True);
                Assert.That(social.TryGetBinding(connection, out var binding), Is.True);
                Assert.That(binding.IsHost, Is.True);
            }
        }

        [Test]
        public void SpectatorRequestRoomRejectsOlderClientBeforeBinding()
        {
            var host = new HoldemClientIdentity("Host");
            using var updated = new HoldemHostCommandBridge(host, HoldemLlmTableDealer.CreateConfig(),
                new SeatId(1), new StableRandom(), utterancePolicy: HoldemLlmTableDealer.CreateUtterancePolicy(), chatEnabled: true);
            var connection = Guid.NewGuid();
            var old = host.AdmissionRequest(); old.supportsSpectatorDealerRequests = false;
            Assert.That(updated.Dispatch(connection, old).Response.error, Is.EqualTo("ClientUpgradeRequired"));
            Assert.That(updated.TryGetBinding(connection, out _), Is.False);
            Assert.That(updated.Dispatch(connection, host.AdmissionRequest()).Response.accepted, Is.True);
        }

        private void CreateRoom(int capacity)
        {
            bridge?.Dispose();
            identities = Enumerable.Range(0, capacity).Select(i => new HoldemClientIdentity("참가자" + i)).ToArray();
            connections = Enumerable.Range(0, capacity).Select(i => Guid.NewGuid()).ToArray();
            bridge = new HoldemHostCommandBridge(identities[0], new HoldemConfig(100, 1, 2),
                new SeatId(1), new StableRandom(), seatCapacity: capacity);
            for (int i = 0; i < capacity; i++) Admit(i);
        }

        [TearDown]
        public void TearDown() => bridge?.Dispose();

        private void StartDealerRoom(int capacity = 2)
        {
            bridge.Dispose();
            identities = Enumerable.Range(0, capacity).Select(i => new HoldemClientIdentity("Player " + i)).ToArray();
            connections = Enumerable.Range(0, capacity).Select(_ => Guid.NewGuid()).ToArray();
            bridge = new HoldemHostCommandBridge(identities[0], HoldemLlmTableDealer.CreateConfig(),
                new SeatId(1), new StableRandom(), utterancePolicy: HoldemLlmTableDealer.CreateUtterancePolicy(),
                seatCapacity: capacity, chatEnabled: true);
            for (int i = 0; i < capacity; i++) { Admit(i); Ready(i); }
            var start = Request(identities[0], "start");
            start.handId = Guid.NewGuid().ToString("N");
            AssertAccepted(bridge.Dispatch(connections[0], start));
        }

        [Test]
        public void FourViewersReceiveContendersOnlyAfterTheLastAllInCall()
        {
            StartDealerRoom(4);
            for (int i = 0; i < 4; i++)
            {
                var host = Read(0);
                Assert.That(host.game.runoutHandsPublic, Is.False);
                for (int viewer = 0; viewer < 4; viewer++)
                    Assert.That(Read(viewer).game.seats.Count(seat => seat.visibleCards.Length == 2), Is.EqualTo(1));
                int actor = host.game.currentSeat - 1;
                var own = Read(actor);
                Act(actor, i == 0 ? BettingActionKind.BetTo : BettingActionKind.Call,
                    i == 0 ? own.game.legal.maximumTarget : 0);
            }

            for (int viewer = 0; viewer < 4; viewer++)
            {
                var locked = Read(viewer).game;
                Assert.That(locked.runoutHandsPublic, Is.True);
                Assert.That(locked.board, Is.Empty);
                Assert.That(locked.seats.SelectMany(seat => seat.visibleCards).Distinct().Count(), Is.EqualTo(8));
            }
        }

        [Test]
        public void RabbitAndVoluntaryFoldedCardsLeaveBoardAndSettlementIntact()
        {
            StartDealerRoom(4);
            var game = Read(0).game;
            var originalCards = Enumerable.Range(0, 4).SelectMany(viewer => Read(viewer).game.seats[viewer].visibleCards).ToArray();
            int first = game.currentSeat - 1;
            Assert.That(game.rabbitCardCount, Is.Zero);
            Assert.That(Disclosure(first, "show-folded", 1).Response.accepted, Is.False);
            Assert.That(Disclosure(first, "rabbit").Response.accepted, Is.False);
            Act(first, BettingActionKind.Fold);
            for (int sides = 1; sides <= 3; sides++)
                Assert.That(Disclosure(first, "show-folded", sides).Response.accepted, Is.False);
            Assert.That(Read((first + 1) % 4).game.seats[first].shownFoldedCards, Is.Null);
            while (!Read(0).game.hasResult) Act(Read(0).game.currentSeat - 1, BettingActionKind.Fold);
            var result = Read(0).game;
            Assert.That(result.rabbitCardCount, Is.EqualTo(3));
            Assert.That(result.rabbitCards, Is.Empty);
            AssertAccepted(Disclosure(first, "show-folded", 2));
            Assert.That(Read((first + 1) % 4).game.seats[first].shownFoldedCards, Is.EqualTo(new[] { -1, originalCards[2 * first + 1] }));
            AssertAccepted(Disclosure(first, "show-folded", 3));
            AssertAccepted(Disclosure(0, "rabbit"));
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var seen = Read(viewer).game;
                Assert.That(seen.rabbitCards, Has.Length.EqualTo(3));
                Assert.That(seen.rabbitCards.Intersect(originalCards), Is.Empty);
                Assert.That(seen.rabbitCards, Is.EqualTo(Read(0).game.rabbitCards));
                Assert.That(seen.board, Is.EqualTo(result.board));
                Assert.That(seen.result.pot, Is.EqualTo(result.result.pot));
                Assert.That(seen.seats[first].shownFoldedCards, Is.EqualTo(originalCards.Skip(first * 2).Take(2)));
            }
        }

        private HoldemRoomPacket Read(int viewer)
        {
            Assert.That(bridge.TryCreateProjection(connections[viewer], out var packet), Is.True);
            return packet;
        }

        private void Act(int actor, BettingActionKind action, long target = 0)
        {
            var own = Read(actor).game;
            var cmd = Request(identities[actor], "act");
            cmd.handId = own.handId;
            cmd.version = own.version;
            cmd.action = (int)action;
            cmd.target = target;
            AssertAccepted(bridge.Dispatch(connections[actor], cmd));
        }

        private HoldemHostDispatchResult Disclosure(int actor, string type, int sides = 0)
        {
            var cmd = Request(identities[actor], type);
            cmd.handId = Read(actor).game.handId;
            cmd.action = sides;
            return bridge.Dispatch(connections[actor], cmd);
        }

        private void FinishOpeningBets()
        {
            for (int i = 0; i < 2; i++)
            {
                Assert.That(bridge.TryCreateProjection(connections[0], out var host), Is.True);
                int actor = host.game.currentSeat - 1;
                Assert.That(bridge.TryCreateProjection(connections[actor], out var own), Is.True);
                var act = Request(identities[actor], "act");
                act.handId = own.game.handId;
                act.version = own.game.version;
                act.action = own.game.legal.check ? 1 : 2;
                AssertAccepted(bridge.Dispatch(connections[actor], act));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PracticeDealerUsesThePlayersRequestEvenWithAStrongerNpcRequest(bool canInterpret)
        {
            StartDealerRoom();
            const string playerLine = "왠지 오늘은 운이 좋을 것 같아";
            const string npcLine = "왕관이 잘 어울리네";
            var analyzer = new HoldemDealerTurnTests.ScriptedAnalyzer()
                .Says(npcLine, MentIntent.CardRequest, Rank.King, null, 4, 4);
            if (canInterpret) analyzer.Says(playerLine, MentIntent.CardRequest, Rank.Seven, null, 1, 1);
            TimeSpan now = TimeSpan.Zero;
            using var dealer = new HoldemLlmTableDealer(bridge, analyzer, practicePlayer: new SeatId(1), monotonicClock: () => now);
            for (int i = 1; i >= 0; i--)
            {
                Assert.That(bridge.TryCreateProjection(connections[i], out var own), Is.True);
                var chat = Request(identities[i], "chat");
                chat.text = i == 0 ? playerLine : npcLine;
                chat.toDealer = true;
                chat.handId = own.game.handId;
                chat.street = own.game.street;
                chat.windowId = own.ownUtterances.windowId;
                Assert.That(bridge.Dispatch(connections[i], chat).Response.accepted, Is.True);
            }
            dealer.Tick();
            FinishOpeningBets();
            dealer.Tick();
            now = TimeSpan.FromSeconds(2);
            for (int tick = 0; tick < 20; tick++) dealer.Tick();
            Assert.That(bridge.TryCreateProjection(connections[0], out var player), Is.True);
            Assert.That(player.game.board.Length, Is.EqualTo(3));
            var selections = HoldemDealerSelectionPacketReader.Read(player);
            Assert.That(selections.Count, Is.EqualTo(canInterpret ? 1 : 0));
            if (canInterpret)
            {
                var selected = selections[0];
                Assert.That(selected.Text, Is.EqualTo(playerLine));
                Assert.That(Card.FromId(player.game.board[selected.BoardIndex.Value]).Rank, Is.EqualTo(Rank.Seven));
            }
            Assert.That(bridge.TryCreateProjection(connections[1], out var npc), Is.True);
            Assert.That(HoldemDealerSelectionPacketReader.Read(npc), Is.Empty);
        }

        [Test]
        public void PracticeDealerAppliesAnExplicitPlayerRankWithNoModelAndAnotherBotRequest()
        {
            StartDealerRoom();
            TimeSpan now = TimeSpan.Zero;
            using var dealer = new HoldemLlmTableDealer(bridge, new HoldemPracticeMentAnalyzer(null),
                practicePlayer: new SeatId(1), monotonicClock: () => now, drawRandom: new NaturalDraw());
            for (int i = 1; i >= 0; i--)
            {
                Assert.That(bridge.TryCreateProjection(connections[i], out var view), Is.True);
                var chat = Request(identities[i], "chat");
                chat.text = i == 0 ? "8" : "다이아 한 장만";
                chat.toDealer = true;
                chat.handId = view.game.handId;
                chat.street = view.game.street;
                chat.windowId = view.ownUtterances.windowId;
                Assert.That(bridge.Dispatch(connections[i], chat).Response.accepted, Is.True);
            }
            dealer.Tick();
            FinishOpeningBets();
            for (int tick = 0; tick < 40; tick++)
            {
                now += TimeSpan.FromMilliseconds(200);
                dealer.Tick();
            }
            Assert.That(bridge.TryCreateProjection(connections[0], out var player), Is.True);
            var selection = HoldemDealerSelectionPacketReader.Read(player).Single();
            Assert.That(selection.Text, Is.EqualTo("8"));
            Assert.That(Card.FromId(player.game.board[selection.BoardIndex.Value]).Rank, Is.EqualTo(Rank.Eight));
        }

        [Test]
        public void HeadlessDealerWithoutAnAnalyzerStillDealsTheFlop()
        {
            StartDealerRoom();
            FinishOpeningBets();

            Assert.That(bridge.TryCreateProjection(connections[0], out var before), Is.True);
            Assert.That(before.game.board, Is.Empty);
            TimeSpan now = TimeSpan.Zero;
            using (var dealer = new HoldemLlmTableDealer(bridge, null, monotonicClock: () => now))
            {
                dealer.Tick();
                now = TimeSpan.FromSeconds(1.59);
                dealer.Tick();
                Assert.That(bridge.TryCreateProjection(connections[1], out var waiting), Is.True);
                Assert.That(waiting.game.pendingBoardCount, Is.EqualTo(3));
                Assert.That(waiting.game.board, Is.Empty);
                now = TimeSpan.FromSeconds(1.6);
                dealer.Tick();
            }
            Assert.That(bridge.TryCreateProjection(connections[1], out var after), Is.True);
            Assert.That(after.game.street, Is.EqualTo((int)HoldemStreet.Flop));
            Assert.That(after.game.board, Has.Length.EqualTo(3));
            Assert.That(after.game.board.Distinct().Count(), Is.EqualTo(3));
            Assert.That(after.game.seats[0].visibleCards, Is.Empty);
        }

        [Test]
        public void NaturalDrawWaitsForAllDesignatedLinesEvenAfterTheMinimumDelay()
        {
            StartDealerRoom();
            var analyzer = new HoldemDealerTurnTests.ScriptedAnalyzer();
            var replies = new[] { new TaskCompletionSource<MentAnalysisResult>(), new TaskCompletionSource<MentAnalysisResult>() };
            TimeSpan now = TimeSpan.Zero;
            using var dealer = new HoldemLlmTableDealer(bridge, analyzer, monotonicClock: () => now, drawRandom: new NaturalDraw());
            for (int i = 0; i < replies.Length; i++)
            {
                var reply = replies[i];
                Assert.That(bridge.TryCreateProjection(connections[i], out var view), Is.True);
                var chat = Request(identities[i], "chat");
                chat.text = "테스트 멘트 " + i;
                chat.toDealer = true;
                chat.handId = view.game.handId;
                chat.street = view.game.street;
                chat.windowId = view.ownUtterances.windowId;
                analyzer.Replies[chat.text] = _ => reply.Task;
                Assert.That(bridge.Dispatch(connections[i], chat).Response.accepted, Is.True);
            }
            dealer.Tick();
            FinishOpeningBets();
            dealer.Tick();
            now = TimeSpan.FromSeconds(3);
            var intent = MentAnalysisResult.Success(new MentAnalysis(MentIntent.CardRequest, Rank.Seven, null, 4, 4), "{}");
            replies[0].SetResult(intent);
            dealer.Tick();
            dealer.Tick();
            Assert.That(bridge.TryCreateProjection(connections[0], out var waiting), Is.True);
            Assert.That(waiting.game.board, Is.Empty);
            Assert.That(waiting.game.pendingBoardCount, Is.EqualTo(3));
            replies[1].SetResult(intent);
            dealer.Tick();
            dealer.Tick();
            Assert.That(bridge.TryCreateProjection(connections[0], out var revealed), Is.True);
            Assert.That(revealed.game.board, Has.Length.EqualTo(3));
            Assert.That(revealed.game.pendingBoardCount, Is.Zero);
            Assert.That(HoldemDealerSelectionPacketReader.Read(revealed), Is.Empty);
        }

        private sealed class NaturalDraw : IRandomSource
        {
            public int NextInt(int exclusiveMax) => 0;
        }

        [TestCase(Rank.King, Rank.Eight, 100, PracticeStyle.Balanced, BettingActionKind.Fold)]
        [TestCase(Rank.Ace, Rank.Ace, 100, PracticeStyle.Balanced, BettingActionKind.Call)]
        [TestCase(Rank.King, Rank.Eight, 2, PracticeStyle.Balanced, BettingActionKind.Call)]
        [TestCase(Rank.Ace, Rank.Nine, 100, PracticeStyle.Pressure, BettingActionKind.Call)]
        [TestCase(Rank.Ace, Rank.Nine, 100, PracticeStyle.Selective, BettingActionKind.Fold)]
        [TestCase(Rank.Seven, Rank.Two, 100, PracticeStyle.Pressure, BettingActionKind.Fold)]
        public void PracticeBotPricesAnAllInAgainstItsOwnStack(Rank high, Rank low, long opposingStack,
            PracticeStyle style, BettingActionKind expected)
        {
            var caller = new SeatId(1);
            var shover = new SeatId(2);
            var first = new Card(high, Suit.Spades).Id;
            var second = new Card(low, Suit.Clubs).Id;
            var session = new HoldemSession(Guid.NewGuid(), HoldemLlmTableDealer.CreateConfig(),
                ChipLedger.Create(new[] { new SeatChips(caller, 100), new SeatChips(shover, opposingStack) }),
                new[] { caller, shover }, caller, new PracticeDeck(first, second));
            Assert.That(session.StartNextHand(Guid.NewGuid(), Guid.NewGuid(), session.Version).Accepted, Is.True);
            var opening = session.GetSnapshot(shover);
            Assert.That(opening.CurrentSeat, Is.EqualTo(shover));
            Assert.That(session.Submit(shover, HoldemCommand.Act(session.SessionId, opening.HandId,
                Guid.NewGuid(), shover, session.Version, BettingAction.BetTo(opening.OwnStack))).Accepted, Is.True);
            var view = session.GetSnapshot(caller);
            Assert.That(Enumerable.Range(0, 2).Select(view.GetOwnCard).Select(card => card.Id),
                Is.EquivalentTo(new[] { first, second }));
            var policy = new HoldemNpcPolicy(512, style);
            Assert.That(policy.Choose(view, new ChoiceRandom()).Kind, Is.EqualTo(expected));
        }

        private sealed class PracticeDeck : IRandomSource
        {
            private readonly System.Collections.Generic.Queue<int> swaps = new();

            public PracticeDeck(int firstHole, int secondHole)
            {
                int[] prefix = { 0, firstHole, 1, secondHole };
                var deck = Enumerable.Range(0, Card.DeckSize).ToArray();
                var desired = prefix.Concat(deck.Except(prefix)).ToArray();
                for (int i = deck.Length - 1; i > 0; i--)
                {
                    int at = Array.IndexOf(deck, desired[i]);
                    swaps.Enqueue(at);
                    (deck[i], deck[at]) = (deck[at], deck[i]);
                }
            }

            public int NextInt(int maximum) => swaps.Count > 0 ? swaps.Dequeue() : maximum - 1;
        }

        private sealed class ChoiceRandom : IRandomSource
        {
            private readonly Random random = new(332);
            public int NextInt(int maximum) => random.Next(maximum);
        }

        [TestCase("other"), TestCase("self"), TestCase("absent"), TestCase("all-in")]
        public void OnlyAcceptedPaidActionsCarryACosmeticThrowToEveryViewer(string aim)
        {
            CreateRoom(4);
            for (int i = 0; i < 4; i++) Ready(i);
            var start = Request(identities[0], "start");
            start.handId = Guid.NewGuid().ToString("N");
            AssertAccepted(bridge.Dispatch(connections[0], start));
            Assert.That(bridge.TryCreateProjection(connections[0], out var room), Is.True);
            int actor = room.game.currentSeat;
            int other = actor % 4 + 1;
            Assert.That(bridge.TryCreateProjection(connections[actor - 1], out var own), Is.True);
            var bet = Request(identities[actor - 1], "act");
            bet.handId = own.game.handId;
            bet.version = own.game.version;
            bet.action = aim == "all-in" ? (int)BettingActionKind.RaiseTo : (int)BettingActionKind.Call;
            bet.target = aim == "all-in" ? own.game.legal.maximumTarget : 0;
            bet.chipAimSeat = aim == "self" ? actor : aim == "absent" ? 9 : other;
            AssertAccepted(bridge.Dispatch(connections[actor - 1], bet));
            for (int i = 0; i < 4; i++)
            {
                Assert.That(bridge.TryCreateProjection(connections[i], out var view), Is.True);
                var history = HoldemHistoryPacketReader.Read(view);
                var entry = history.GetEntry(history.Count - 1);
                Assert.That(entry.Seat.Value, Is.EqualTo(actor));
                Assert.That(entry.ChipAimSeat, Is.EqualTo(aim == "other" ? other : 0));
                Assert.That(view.game.pot, Is.EqualTo(own.game.pot + entry.Amount));
            }
        }

        [TestCase(2), TestCase(3), TestCase(4)]
        public void BoardPreviewDealsOnlyOneStreetAndKeepsHoleCardsPrivate(int capacity)
        {
            CreateRoom(capacity);
            for (int i = 0; i < capacity; i++) Ready(i);
            var start = Request(identities[0], "start");
            start.handId = Guid.NewGuid().ToString("N");
            AssertAccepted(bridge.Dispatch(connections[0], start));

            foreach (int expected in new[] { 3, 4, 5 })
            {
                Assert.That(bridge.AdvanceBoardPreview(), Is.True);
                Assert.That(bridge.TryCreateProjection(connections[0], out var host), Is.True);
                Assert.That(bridge.TryCreateProjection(connections[1], out var guest), Is.True);
                Assert.That(host.game.board, Has.Length.EqualTo(expected));
                Assert.That(guest.game.board, Is.EqualTo(host.game.board));
                Assert.That(guest.game.seats[0].visibleCards, Is.Empty);
                Assert.That(guest.game.seats[1].visibleCards, Has.Length.EqualTo(2));
            }
            Assert.That(bridge.AdvanceBoardPreview(), Is.False);
        }

        [TestCase(2), TestCase(3), TestCase(4)]
        public void DispatchUsesCallerBoundSeatsAndPrivateProjectionsThroughPayout(int capacity)
        {
            CreateRoom(capacity);
            for (int i = 0; i < capacity; i++) Ready(i);
            var start = Request(identities[0], "start");
            start.handId = Guid.NewGuid().ToString("N");
            AssertAccepted(bridge.Dispatch(connections[0], start));

            for (int viewer = 0; viewer < capacity; viewer++)
            {
                Assert.That(bridge.TryCreateProjection(connections[viewer], out var packet), Is.True);
                Assert.That(packet.viewerSeat, Is.EqualTo(viewer + 1));
                Assert.That(packet.game.seats.Sum(s => s.visibleCards.Length), Is.EqualTo(2));
                Assert.That(packet.game.seats[viewer].visibleCards.Length, Is.EqualTo(2));
                for (int opponent = 0; opponent < capacity; opponent++)
                    if (opponent != viewer) Assert.That(packet.game.seats[opponent].visibleCards, Is.Empty);
            }

            HoldemRoomPacket host = null;
            for (int step = 0; step < 40; step++)
            {
                Assert.That(bridge.TryCreateProjection(connections[0], out host), Is.True);
                if (host.game.hasResult) break;
                int actor = host.game.currentSeat - 1;
                Assert.That(bridge.TryCreateProjection(connections[actor], out var own), Is.True);
                var act = Request(identities[actor], "act");
                act.handId = own.game.handId; act.version = own.game.version;
                act.action = own.game.legal.check ? 1 : 2;
                AssertAccepted(bridge.Dispatch(connections[actor], act));
            }

            Assert.That(host.game.hasResult, Is.True);
            Assert.That(host.game.result.kind, Is.EqualTo((int)HoldemResultKind.Showdown));
            Assert.That(host.game.result.pots.Sum(p => p.payouts.Sum(a => a.amount)), Is.EqualTo(host.game.result.pot));
            Assert.That(host.game.seats.Sum(s => s.stack), Is.EqualTo(100 * capacity));
        }

        [TestCase(2), TestCase(3), TestCase(4)]
        public void DisconnectAndPrivateAdmissionKeyRestoreSameSeatWithoutLeakingOtherCards(int capacity)
        {
            CreateRoom(capacity);
            for (int i = 0; i < capacity; i++) Ready(i);
            var start = Request(identities[0], "start"); start.handId = Guid.NewGuid().ToString("N");
            AssertAccepted(bridge.Dispatch(connections[0], start));
            Assert.That(bridge.TryCreateProjection(connections[1], out var before), Is.True);

            Guid oldConnection = connections[1];
            Assert.That(bridge.Disconnect(oldConnection), Is.EqualTo(HoldemRoomError.None));
            Assert.That(bridge.TryCreateProjection(oldConnection, out _), Is.False);
            Assert.That(bridge.TryCreateProjection(connections[0], out var paused), Is.True);
            Assert.That(paused.paused, Is.True);

            connections[1] = Guid.NewGuid();
            var request = identities[1].AdmissionRequest();
            var resumed = bridge.Dispatch(connections[1], request);
            Assert.That(resumed.CloseConnection, Is.False);
            Assert.That(identities[1].TryConfirmAdmission(resumed.Response, request.id), Is.True);
            Assert.That(resumed.Response.seat, Is.EqualTo(2));
            Assert.That(resumed.CallerProjection.paused, Is.False);
            Assert.That(resumed.CallerProjection.game.version, Is.EqualTo(before.game.version));
            Assert.That(resumed.CallerProjection.game.seats[1].visibleCards,
                Is.EqualTo(before.game.seats[1].visibleCards));
            for (int i = 0; i < capacity; i++)
                if (i != 1) Assert.That(resumed.CallerProjection.game.seats[i].visibleCards, Is.Empty);
        }

        [TestCase(2), TestCase(3), TestCase(4)]
        public void FullRoomDoesNotGiveADisconnectedSeatToANewIdentity(int capacity)
        {
            CreateRoom(capacity);
            bridge.Disconnect(connections[1]);
            var intruder = new HoldemClientIdentity("새 참가자");
            var denied = bridge.Dispatch(Guid.NewGuid(), intruder.AdmissionRequest());
            Assert.That(denied.Response.accepted, Is.False);
            Assert.That(denied.Response.error, Is.EqualTo("Full"));
            Assert.That(denied.CallerProjection, Is.Null);
            connections[1] = Guid.NewGuid();
            Admit(1);
            Assert.That(identities[1].Seat, Is.EqualTo(2));
        }

        [Test]
        public void InvalidEnvelopeIsFatalAndAdmissionConfirmationRejectsForeignResponse()
        {
            var fatal = bridge.Dispatch(Guid.NewGuid(), new HoldemWireRequest
            { protocol = 999, type = "ready", id = Guid.NewGuid().ToString("N") });
            Assert.That(fatal.CloseConnection, Is.True);
            Assert.That(fatal.Response, Is.Null);
            Assert.That(fatal.CallerProjection, Is.Null);

            var identity = new HoldemClientIdentity("새 손님");
            var request = identity.AdmissionRequest();
            var foreign = new HoldemWireResponse
            {
                protocol = HoldemRoomPacketMapper.ProtocolVersion,
                type = "admitted", id = Guid.NewGuid().ToString("N"), accepted = true,
                sessionId = Guid.NewGuid().ToString("N"), seat = 2
            };
            Assert.That(identity.TryConfirmAdmission(foreign, request.id), Is.False);
            Assert.That(identity.SessionId, Is.Null);
            Assert.That(identity.Seat, Is.Zero);
        }

        private void Admit(int index)
        {
            var request = identities[index].AdmissionRequest();
            var result = bridge.Dispatch(connections[index], request);
            Assert.That(result.CloseConnection, Is.False);
            Assert.That(result.Response.type, Is.EqualTo("admitted"));
            Assert.That(result.CallerProjection, Is.Not.Null);
            Assert.That(identities[index].TryConfirmAdmission(result.Response, request.id), Is.True);
        }

        [Test]
        public void SharedAdmissionRequiresCapabilityWithoutTakingOrReplacingASeat()
        {
            bridge.Dispose();
            // These are fresh identities: they must not carry the previous room's session.
            identities = new[] { new HoldemClientIdentity("방장"), new HoldemClientIdentity("손님") };
            bridge = new HoldemHostCommandBridge(identities[0], HoldemConfig.CreateSharedAnteFixed(100, 5, 5,
                HoldemAccusationMode.Disabled), new SeatId(1), new StableRandom(), seatCapacity: 2);
            var request = identities[0].AdmissionRequest(); request.supportsFixedBetting = false;
            Assert.That(bridge.Dispatch(connections[0], request).Response.error, Is.EqualTo("ClientUpgradeRequired"));
            Admit(0);
            request = identities[1].AdmissionRequest(); request.supportsFixedBetting = false;
            Assert.That(bridge.Dispatch(connections[1], request).Response.error, Is.EqualTo("ClientUpgradeRequired"));
            Assert.That(bridge.TryCreateProjection(connections[0], out var before), Is.True);
            Assert.That(before.members.Length, Is.EqualTo(1));
            Admit(1); bridge.Disconnect(connections[1]); connections[1] = Guid.NewGuid();
            request = identities[1].AdmissionRequest(); request.supportsFixedBetting = false;
            Assert.That(bridge.Dispatch(connections[1], request).Response.error, Is.EqualTo("ClientUpgradeRequired"));
            Admit(1);
            Assert.That(identities[1].Seat, Is.EqualTo(2));
            Assert.That(bridge.TryCreateProjection(connections[1], out var resumed), Is.True);
            Assert.That(resumed.rules.bettingPolicy, Is.EqualTo((int)HoldemBettingPolicy.SharedAnteFixed));
        }

        private void Ready(int index)
        {
            var request = Request(identities[index], "ready"); request.ready = true;
            AssertAccepted(bridge.Dispatch(connections[index], request));
        }

        private static HoldemWireRequest Request(HoldemClientIdentity identity, string type) => new HoldemWireRequest
        {
            protocol = HoldemRoomPacketMapper.ProtocolVersion,
            type = type,
            id = Guid.NewGuid().ToString("N"),
            sessionId = identity.SessionId
        };

        private static void AssertAccepted(HoldemHostDispatchResult result)
        {
            Assert.That(result.CloseConnection, Is.False);
            Assert.That(result.Response.type, Is.EqualTo("receipt"));
            Assert.That(result.Response.accepted, Is.True, result.Response.error);
        }

        private sealed class StableRandom : IRandomSource
        {
            private int calls;
            public int NextInt(int exclusiveMax) => ++calls % 52 == 0 ? 3 : exclusiveMax - 1;
        }
    }
}

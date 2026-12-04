using System.Globalization;
using System.Text.RegularExpressions;
using Poker.Foundation;

namespace Poker.Application
{
    /// <summary>Reads a literal card request without interpreting ordinary table talk.</summary>
    public static class HoldemPracticeRequest
    {
        private const string Ranks = "10|[2-9JQKA]|잭|퀸|킹|에이스";
        private const string Suits = "클로버|클럽|다이아몬드|다이아|하트|스페이드|[♣♦♥♠]";
        private static readonly Regex Literal = new Regex(
            @"^\s*(?:딜러님?\s*[,，]?\s*)?(?:숫자\s*)?(?:(?<rank>" + Ranks + @")\s*(?<suit>" + Suits
            + @")?|(?<suit>" + Suits + @")\s*(?<rank>" + Ranks + @")?)"
            + @"(?:\s*(?:이|가|을|를))?(?:\s*카드)?(?:\s*(?:좀|한\s*장\s*만?\s*(?:더)?))?"
            + @"(?:\s*(?:주세요|줘(?:요)?|부탁(?:해(?:요)?|합니다)?|필요해(?:요)?|보고\s*싶어(?:요|서)?|보고\s*싶은데(?:요)?|나왔으면(?:\s*좋겠다)?))?"
            + @"[.!?…~\s]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool TryParse(string text, out Rank? rank, out Suit? suit)
        {
            rank = null;
            suit = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var match = Literal.Match(text);
            if (!match.Success) return false;
            string value = match.Groups["rank"].Value.ToUpperInvariant();
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int numeric))
                rank = (Rank)numeric;
            else rank = value switch
            {
                "J" or "잭" => Rank.Jack,
                "Q" or "퀸" => Rank.Queen,
                "K" or "킹" => Rank.King,
                "A" or "에이스" => Rank.Ace,
                _ => null
            };
            suit = match.Groups["suit"].Value switch
            {
                "클로버" or "클럽" or "♣" => Suit.Clubs,
                "다이아몬드" or "다이아" or "♦" => Suit.Diamonds,
                "하트" or "♥" => Suit.Hearts,
                "스페이드" or "♠" => Suit.Spades,
                _ => null
            };
            return rank.HasValue || suit.HasValue;
        }
    }
}

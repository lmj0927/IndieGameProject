using System.Threading;
using System.Threading.Tasks;
using Poker.Application;

namespace Poker.Llm
{
    /// <summary>A solo table can read an explicit card request while the local model warms up.</summary>
    public sealed class HoldemPracticeMentAnalyzer : IMentAnalyzer
    {
        private readonly IMentAnalyzer model;

        public HoldemPracticeMentAnalyzer(IMentAnalyzer model) => this.model = model;

        public bool IsReady => true;

        public async Task<MentAnalysisResult> AnalyzeAsync(string ment, HoldemDealerCards cards, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (HoldemPracticeRequest.TryParse(ment, out var rank, out var suit))
            {
                var analysis = new MentAnalysis(MentIntent.CardRequest, rank, suit, MentAnalysis.MaxLevel, MentAnalysis.MaxLevel);
                return MentAnalysisResult.Success(analysis, "").WithInterpretation("멘트에서 요청한 카드");
            }

            if (model == null) return MentAnalysisResult.Success(MentAnalysis.NoIntent, "");
            while (!model.IsReady) await Task.Delay(200, cancellationToken);
            return await model.AnalyzeAsync(ment, cards, cancellationToken);
        }
    }
}

using GovUK.Dfe.AI.Agents.Evaluation.Options;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;

/// <summary>The checks in code the built-in rubrics use, made of each answer.</summary>
internal static class BuiltInChecks
{
    /// <summary>Their names, without the checks made across the whole run (<see cref="CheckNames.AcrossRun"/>).</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        CheckNames.FiguresGrounded, CheckNames.MustNotInclude, CheckNames.MustInclude, CheckNames.RequiredSections,
        CheckNames.BannedPhrases, CheckNames.Readability, CheckNames.PlainMarkdown, CheckNames.DatesInWords, CheckNames.PersonalData,
        CheckNames.SensitiveValues, CheckNames.CitationsExist,
    ];

    public static IReadOnlyList<IAnswerCheck> Create(QualityGateSettings settings) =>
    [
        new FiguresGroundedCheck(), new MustNotIncludeCheck(), new MustIncludeCheck(), new RequiredSectionsCheck(),
        new BannedPhrasesCheck(settings), new ReadabilityCheck(settings), new PlainMarkdownCheck(), new DatesInWordsCheck(), new PersonalDataCheck(),
        new SensitiveValuesCheck(), new CitationsExistCheck(),
    ];
}

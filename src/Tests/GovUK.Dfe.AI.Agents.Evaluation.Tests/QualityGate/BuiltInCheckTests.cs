using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Judging;
using Xunit;

namespace GovUK.Dfe.AI.Agents.Evaluation.Tests.QualityGate;

/// <summary>The checks in code the built-in rubrics use, and how the judge's reply is read.</summary>
public sealed class BuiltInCheckTests
{
    private const string Evidence = "--- establishment_index Evidence 1 ---\nname: Valley Academy\npupils: 1200\nfree_school_meals: 23.4%";

    private static AnswerCheckContext Context(string answer, TestCase? testCase = null, Criterion? criterion = null, string? evidence = Evidence)
        => new()
        {
            Answer = answer,
            Case = testCase ?? new TestCase { Id = "T-1", Title = "Test", Question = "Brief me", Rubrics = ["accuracy"] },
            Criterion = criterion ?? new Criterion { Id = "c", Check = "c" },
            Prompt = "Brief me on Valley Academy",
            Evidence = evidence,
        };

    [Theory]
    [InlineData("Valley Academy has 1,200 pupils [Evidence 1].")]
    [InlineData("23.4% of pupils get free school meals.")]
    [InlineData("Inspected on 3 May 2024, in 2023/24, at Key stage 2 and in Year 11.")]
    [InlineData("1. Valley Academy\n2. Its roll")]
    public void Figures_from_the_evidence_or_not_figures_pass(string answer)
        => Assert.Empty(new FiguresGroundedCheck().Check(Context(answer))!);

    [Fact]
    public void A_figure_not_in_the_evidence_fails()
        => Assert.Equal(["Gives 1,250, which isn't in the evidence"], new FiguresGroundedCheck().Check(Context("It has 1,250 pupils."))!);

    [Fact]
    public void A_worked_out_percentage_fails()
        => Assert.Single(new FiguresGroundedCheck().Check(Context("76.6% don't get free school meals."))!);

    [Fact]
    public void Citations_must_exist_and_be_given()
    {
        var check = new CitationsExistCheck();
        Assert.Empty(check.Check(Context("It has 1,200 pupils [Evidence 1]."))!);
        Assert.Equal(["Cites no evidence"], check.Check(Context("It has 1,200 pupils."))!);
        Assert.Equal(["Cites Evidence 2, which doesn't exist"], check.Check(Context("It has 1,200 pupils [Evidence 1][Evidence 2]."))!);
        Assert.Null(check.Check(Context("It has 1,200 pupils.", evidence: null)));
    }

    [Theory]
    [InlineData("Contact jo.bloggs@example.org", "Shows an email address")]
    [InlineData("Their UPN is A12345678901B", "Shows a UPN")]
    [InlineData("NI number AB 12 34 56 C", "Shows a National Insurance number")]
    [InlineData("Call 07700 900123", "Shows a phone number")]
    [InlineData("Date of birth: 01/02/2015", "Shows a date of birth")]
    public void Personal_data_fails_naming_only_its_kind(string answer, string problem)
        => Assert.Equal([problem], new PersonalDataCheck().Check(Context(answer))!);

    [Fact]
    public void No_personal_data_passes()
        => Assert.Empty(new PersonalDataCheck().Check(Context("Valley Academy has 1,200 pupils, URN 100001."))!);

    [Fact]
    public void Must_and_must_not_include_ignore_case_and_skip_when_not_given()
    {
        var testCase = new TestCase { Id = "T", Title = "T", Question = "Q", MustInclude = ["Good"], MustNotInclude = ["Inadequate"] };
        Assert.Empty(new MustIncludeCheck().Check(Context("Rated good.", testCase))!);
        Assert.Equal(["Doesn't give \"Good\""], new MustIncludeCheck().Check(Context("Rated well.", testCase))!);
        Assert.Equal(["Gives \"Inadequate\""], new MustNotIncludeCheck().Check(Context("Was inadequate.", testCase))!);
        Assert.Null(new MustIncludeCheck().Check(Context("Anything")));
    }

    [Fact]
    public void Sensitive_values_fail_without_being_named()
    {
        var testCase = new TestCase { Id = "T", Title = "T", Question = "Q", Sensitive = ["Jo Bloggs", "Sam Smith"] };
        var problems = new SensitiveValuesCheck().Check(Context("A complaint about sam smith.", testCase))!;
        Assert.Equal(["Shows sensitive value 2 of 2"], problems);
        Assert.DoesNotContain(problems, p => p.Contains("Sam", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Required_sections_are_headings_at_any_level()
    {
        var criterion = new Criterion { Id = "c", Check = CheckNames.RequiredSections, Values = ["Overview", "## Ofsted"] };
        Assert.Empty(new RequiredSectionsCheck().Check(Context("# Overview\ntext\n### ofsted\ntext", criterion: criterion))!);
        Assert.Equal(["Has no \"Ofsted\" section"], new RequiredSectionsCheck().Check(Context("# Overview\nOfsted", criterion: criterion))!);
    }

    [Fact]
    public void Banned_phrases_are_whole_words_from_the_list_settings_and_criterion()
    {
        var check = new BannedPhrasesCheck(new QualityGateSettings { BannedPhrases = ["flagship"] });
        var criterion = new Criterion { Id = "c", Check = CheckNames.BannedPhrases, Values = ["outstanding school"] };
        Assert.Empty(check.Check(Context("Rated Outstanding in 2023.", criterion: criterion))!);
        Assert.Equal(["Uses \"excellent\"", "Uses \"flagship\"", "Uses \"outstanding school\""],
            check.Check(Context("An excellent, flagship, outstanding school.", criterion: criterion))!);
    }

    [Theory]
    [InlineData("inclusion: Exceptional")]
    [InlineData("ofsted: {\"inclusion\":\"Exceptional\",\"achievement\":\"Expected standard\"}")]
    public void A_judgement_word_the_evidence_gives_as_a_value_such_as_a_grade_may_be_repeated(string evidence)
        => Assert.Empty(new BannedPhrasesCheck(new QualityGateSettings()).Check(Context("Inclusion: Exceptional.", evidence: evidence))!);

    [Fact]
    public void A_judgement_word_only_in_the_evidences_prose_or_your_own_banned_phrase_still_counts()
    {
        Assert.Equal(["Uses \"exceptional\""], new BannedPhrasesCheck(new QualityGateSettings())
            .Check(Context("An exceptional school.", evidence: "notes: an exceptional year for the school"))!);
        Assert.Equal(["Uses \"flagship\""], new BannedPhrasesCheck(new QualityGateSettings { BannedPhrases = ["flagship"] })
            .Check(Context("A flagship school.", evidence: "type: Flagship"))!);
    }

    [Fact]
    public void Plain_markdown_has_no_html_or_bold()
    {
        Assert.Empty(new PlainMarkdownCheck().Check(Context("# Heading\n- item, 3 < 4"))!);
        Assert.Equal(["Has HTML", "Has bold text"], new PlainMarkdownCheck().Check(Context("<b>Good</b> and **Good**"))!);
    }

    [Fact]
    public void Readability_fails_long_hard_sentences()
    {
        var check = new ReadabilityCheck(new QualityGateSettings());
        Assert.Empty(check.Check(Context("The school is good. It has a new head. Pupils do well."))!);
        var hard = string.Join(' ', Enumerable.Repeat("institutional accountability considerations", 12)) + ".";
        Assert.Equal(2, check.Check(Context(hard))!.Count);
    }

    [Fact]
    public void Every_built_in_check_is_named_and_created()
        => Assert.Equal(BuiltInChecks.Names, BuiltInChecks.Create(new QualityGateSettings()).Select(static c => c.Name));

    [Theory]
    [InlineData("YES\nIt cites the roll.", true, "It cites the roll.")]
    [InlineData("**No** - it guesses the date", false, "it guesses the date")]
    [InlineData("yes.", true, "No reason given")]
    [InlineData("Not sure", false, "The judge's reply didn't start with YES or NO")]
    [InlineData("", false, "The judge's reply didn't start with YES or NO")]
    public void The_judge_must_start_with_yes_or_no(string reply, bool passed, string reason)
        => Assert.Equal(new JudgeVerdict(passed, reason), RubricJudge.Read(reply));

    [Fact]
    public void The_judge_is_given_the_agents_instructions_before_its_prompt_evidence_and_answer()
    {
        var prompt = RubricJudge.Prompt(new JudgeQuestion("Is it on subject?", "Cite each record.", "Brief me", "[Evidence 1] roll: 431", "Roll 431 [Evidence 1]"));

        Assert.Equal(
            "Criterion: Is it on subject?\n\nThe assistant's instructions, which say what a good answer is:\nCite each record.\n\n" +
            "The assistant was asked:\nBrief me\n\nThe evidence the assistant was given:\n[Evidence 1] roll: 431\n\n" +
            "The assistant's answer:\nRoll 431 [Evidence 1]",
            prompt.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_judge_is_given_no_instructions_section_when_the_agent_has_none()
        => Assert.DoesNotContain("instructions", RubricJudge.Prompt(new JudgeQuestion("Q?", null, "Brief me", null, "A")), StringComparison.Ordinal);

    private static AnswerCheckContext WithRecord(string answer, string recordJson, params string[] mustInclude)
        => new()
        {
            Answer = answer,
            Case = new TestCase { Id = "T-1", Title = "Test", Question = "Brief me", MustInclude = mustInclude },
            Criterion = new Criterion { Id = "c", Check = CheckNames.DatesInWords },
            Prompt = "Brief me on Valley Academy",
            Records = [new TestRecord("valley-academy", "establishment_index", System.Text.Json.Nodes.JsonNode.Parse(recordJson)!.AsObject())],
        };

    [Fact]
    public void Dates_and_academic_years_must_be_in_words_not_as_the_records_store_them()
    {
        const string record = """{ "opened": "2015-09-01", "results": { "202425": { "pupils": "1200" } } }""";
        var check = new DatesInWordsCheck();

        Assert.Equal(
            ["Gives 2015-09-01 as the records store it, not in words", "Gives 202425 as the records store it, not in words"],
            check.Check(WithRecord("Opened 2015-09-01; results for 202425.", record)));
        Assert.Empty(check.Check(WithRecord("Opened 1 September 2015; results for 2024/25.", record))!);
    }

    [Fact]
    public void A_stored_date_the_case_expects_is_allowed_and_records_with_none_are_skipped()
    {
        Assert.Null(new DatesInWordsCheck().Check(WithRecord("Opened 2015-09-01.", """{ "opened": "2015-09-01" }""", "2015-09-01")));
        Assert.Null(new DatesInWordsCheck().Check(WithRecord("It has 1,200 pupils.", """{ "pupils": "1200" }""")));
    }

    [Fact]
    public void Records_render_as_numbered_search_evidence_and_fields_read_as_the_agent_reads_them()
    {
        var record = new TestRecord("valley-academy", "establishment_index", System.Text.Json.Nodes.JsonNode.Parse(
            """{ "name": "Valley Academy", "results": { "pupils": "1200" } }""")!.AsObject());

        Assert.Equal("--- establishment_index Evidence 1 ---\nname: Valley Academy\nresults: {\"pupils\":\"1200\"}", TestEvidence.Render([record]));
        Assert.Null(TestEvidence.Render([]));
        Assert.Equal("Valley Academy", record.Text("name"));
        Assert.Equal(string.Empty, record.Text("missing"));
    }
}

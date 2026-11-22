using Avalonia;
using Kryvnoq.Desktop.Models;
using Kryvnoq.Desktop.Services;
using Kryvnoq.Desktop.ViewModels;
using Kryvnoq.Tests.Infrastructure;

namespace Kryvnoq.Tests;

public sealed class ViewModelTests
{
    private const string EmptyDashboard = """
        {"vulnerabilities":[],"counts":{"severe":0,"high":0,"medium":0,"low":0,"info":0,"unknown":0,"total":0},"page":1,"pageSize":50,"filteredCount":0}
        """;

    [Fact]
    public async Task RefreshCancelsTheSupersededDashboardRequest()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler(async (requestNumber, _, cancellationToken) =>
        {
            if (requestNumber == 1)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return FakeApiHandler.JsonResponse(EmptyDashboard);
        });
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        var oldRequest = await handler.ReadRequestAsync();

        var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        var currentRequest = await handler.ReadRequestAsync();
        await refresh;

        Assert.True(oldRequest.CancellationToken.IsCancellationRequested);
        Assert.Contains("status=All", currentRequest.Url);
    }

    [Fact]
    public async Task SavingNonActiveDispositionKeepsFindingSelectedAndVisible()
    {
        using var userData = new TemporaryUserData();
        var saved = 0;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/dashboard/summary" => FakeApiHandler.JsonResponse(DashboardWithFinding(
                    Volatile.Read(ref saved) == 0 ? "Active" : "Remediated")),
                "/api/vulnerabilities/1/status" when request.Method == HttpMethod.Put =>
                    SaveAndRespond(() => Interlocked.Exchange(ref saved, 1)),
                "/api/tutorials" => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}"),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        Assert.Equal("All", settings.DefaultStatusFilter);
        settings.DefaultStatusFilter = "Active";
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.Tickets.Count == 1);

        viewModel.IsChatExpanded = false;
        viewModel.SelectedTicket = viewModel.Tickets[0];
        viewModel.SelectedDisposition = "Remediated";
        await viewModel.SaveTriageCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => !viewModel.IsBusy);

        var refresh = await ReadRequestUntilAsync(handler, request =>
            request.Method == HttpMethod.Get && request.Url.StartsWith("/api/dashboard/summary", StringComparison.Ordinal) &&
            request.Url.Contains("status=All", StringComparison.Ordinal));
        Assert.Contains("status=All", refresh.Url);
        Assert.Single(viewModel.Tickets);
        Assert.Equal("Remediated", viewModel.Tickets[0].Status);
        Assert.Equal(viewModel.Tickets[0].Id, viewModel.SelectedTicket?.Id);
        Assert.True(viewModel.IsInspectorOpen);
        Assert.Contains("filter changed to All", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SavingTriageKeepsInspectorOpenAndDisplaysSavedValues()
    {
        using var userData = new TemporaryUserData();
        var saved = 0;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/dashboard/summary" => FakeApiHandler.JsonResponse(
                    DashboardWithFindingAndNote("Active", "Old note")),
                "/api/vulnerabilities/1/status" when request.Method == HttpMethod.Put =>
                    SaveAndRespond(() => Interlocked.Exchange(ref saved, 1)),
                "/api/tutorials" => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}"),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.Tickets.Count == 1);

        viewModel.IsChatExpanded = false;
        viewModel.SelectedTicket = viewModel.Tickets.Single();
        viewModel.IsInspectorOpen = true;
        viewModel.SelectedDisposition = "Remediated";
        viewModel.TriageNote = "Verified after patch deployment.";

        await viewModel.SaveTriageCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => !viewModel.IsBusy);

        Assert.True(Volatile.Read(ref saved) == 1);
        Assert.True(viewModel.IsInspectorOpen);
        Assert.True(viewModel.HasSelectedTicket);
        Assert.Equal("1", viewModel.SelectedTicket?.Id);
        Assert.Equal("Remediated", viewModel.SelectedTicket?.Status);
        Assert.Equal("Verified after patch deployment.", viewModel.SelectedTicket?.TriageNote);
        Assert.Equal("Remediated", viewModel.InspectedTicket?.Status);
        Assert.Equal("Verified after patch deployment.", viewModel.TriageNote);
    }

    [Fact]
    public void TutorialGuideFormattingSeparatesSectionsStepsAndTechnicalCallouts()
    {
        const string instructions = """
            ## Purpose and scope

            Review the case and establish the affected service.

            ## Investigation workflow

            1. Correlate the request ID with the server audit record.
            > Telemetry: Compare HTTP status, request ID, and authorization result.

            ### Telemetry cues, pitfalls, and verification

            Review the gathered records against the approved scope before closure.
            """;

        var sections = TutorialContentFormatter.Parse(instructions);

        Assert.Equal(["Purpose and scope", "Investigation workflow", "Telemetry cues, pitfalls, and verification"],
            sections.Select(section => section.Heading));
        Assert.Contains(sections[0].Blocks, block => block.Kind == "Paragraph" && block.Text.Contains("affected service", StringComparison.Ordinal));
        Assert.Contains(sections[1].Blocks, block => block.IsStep && block.Marker == "1");
        Assert.Contains(sections[1].Blocks, block => block.IsCallout && block.Text.StartsWith("Telemetry:", StringComparison.Ordinal));
        Assert.All(sections[2].Blocks, block => Assert.True(block.IsCallout));
    }

    [Fact]
    public async Task NextPageKeepsInspectedFindingAndTriageNoteOpen()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/dashboard/summary" => FakeApiHandler.JsonResponse(
                    request.RequestUri.Query.Contains("page=2", StringComparison.Ordinal)
                        ? DashboardPageTwo
                        : DashboardPageOne),
                "/api/tutorials" => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}"),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.Tickets.Count == 1 && viewModel.PageCount == 2);

        viewModel.IsChatExpanded = false;
        viewModel.SelectedTicket = viewModel.Tickets[0];
        Assert.True(viewModel.IsInspectorOpen);
        viewModel.TriageNote = "Keep this investigation note visible.";

        await viewModel.NextPageCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Page);
        Assert.Equal("2", viewModel.Tickets.Single().Id);
        Assert.True(viewModel.IsInspectorOpen);
        Assert.True(viewModel.HasSelectedTicket);
        Assert.Null(viewModel.SelectedTicket);
        Assert.Equal("1", viewModel.InspectedTicket?.Id);
        Assert.Equal("SQL injection finding", viewModel.InspectedTicket?.Title);
        Assert.Equal("Keep this investigation note visible.", viewModel.TriageNote);
    }

    [Fact]
    public async Task SelectingFindingWhileTutorIsOpenUpdatesContextWithoutSwitchingByDefault()
    {
        using var userData = new TemporaryUserData();
        var (api, settings) = CreateEmptyApiAndSettings(userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy);

        viewModel.SelectedTicket = CreateFindingTicket();

        Assert.True(viewModel.IsChatExpanded);
        Assert.False(viewModel.IsInspectorOpen);
        Assert.Equal("1", viewModel.InspectedTicket?.Id);
        Assert.True(viewModel.HasSelectedTicket);
        Assert.True(viewModel.IsVulnerabilityContextAttached);
    }

    [Fact]
    public async Task SelectingFindingSwitchesFromTutorWhenPreferenceIsEnabled()
    {
        using var userData = new TemporaryUserData();
        var (api, settings) = CreateEmptyApiAndSettings(userData.Root);
        settings.SwitchToInspectorTabOnSelect = true;
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy);

        viewModel.SelectedTicket = CreateFindingTicket();

        Assert.False(viewModel.IsChatExpanded);
        Assert.False(viewModel.IsGlobalNotesOpen);
        Assert.True(viewModel.IsInspectorOpen);
        Assert.Equal("1", viewModel.InspectedTicket?.Id);
    }

    [Fact]
    public async Task SelectingFindingKeepsPanelsClosedWhenAutoOpenIsDisabled()
    {
        using var userData = new TemporaryUserData();
        var (api, settings) = CreateEmptyApiAndSettings(userData.Root);
        settings.AutoOpenInspectorOnSelect = false;
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root)
        {
            IsChatExpanded = false
        };
        await WaitUntilAsync(() => !viewModel.IsBusy);

        viewModel.SelectedTicket = CreateFindingTicket();

        Assert.False(viewModel.IsInspectorOpen);
        Assert.False(viewModel.IsChatExpanded);
        Assert.False(viewModel.IsGlobalNotesOpen);
        Assert.True(viewModel.HasSelectedTicket);
        Assert.Equal("1", viewModel.InspectedTicket?.Id);
    }

    [Fact]
    public void DrawerSelectionPreferencesPersistAndResetToDefaults()
    {
        using var userData = new TemporaryUserData();
        var api = CreateApiClient(new FakeApiHandler((_, _, _) => Task.FromResult(
            FakeApiHandler.JsonResponse(EmptyDashboard))));
        var settings = new SettingsPageViewModel(api, userData.Root);

        settings.AutoOpenInspectorOnSelect = false;
        settings.SwitchToInspectorTabOnSelect = true;

        var settingsJson = File.ReadAllText(Path.Combine(userData.Root, "settings.json"));
        Assert.Contains("\"AutoOpenInspectorOnSelect\":false", settingsJson, StringComparison.Ordinal);
        Assert.Contains("\"SwitchToInspectorTabOnSelect\":true", settingsJson, StringComparison.Ordinal);

        var reloaded = new SettingsPageViewModel(api, userData.Root);
        Assert.False(reloaded.AutoOpenInspectorOnSelect);
        Assert.True(reloaded.SwitchToInspectorTabOnSelect);

        reloaded.ResetToDefaultsCommand.Execute(null);
        Assert.True(reloaded.AutoOpenInspectorOnSelect);
        Assert.False(reloaded.SwitchToInspectorTabOnSelect);
    }

    [Fact]
    public async Task SelectingFindingWhileGlobalNotesAreOpenDoesNotSwitchByDefault()
    {
        using var userData = new TemporaryUserData();
        var (api, settings) = CreateEmptyApiAndSettings(userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root)
        {
            IsChatExpanded = false,
            IsGlobalNotesOpen = true
        };
        await WaitUntilAsync(() => !viewModel.IsBusy);

        viewModel.SelectedTicket = CreateFindingTicket();

        Assert.True(viewModel.IsGlobalNotesOpen);
        Assert.False(viewModel.IsInspectorOpen);
        Assert.Equal("1", viewModel.InspectedTicket?.Id);
        Assert.True(viewModel.IsVulnerabilityContextAttached);
    }

    [Fact]
    public async Task NewSearchCancelsTheInFlightDashboardQuery()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler(async (requestNumber, _, cancellationToken) =>
        {
            if (requestNumber == 1)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return FakeApiHandler.JsonResponse(EmptyDashboard);
        });
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        var oldRequest = await handler.ReadRequestAsync();

        viewModel.SearchText = "plugin-42";
        var searchRequest = await handler.ReadRequestAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await WaitUntilAsync(() => !viewModel.IsBusy);

        Assert.True(oldRequest.CancellationToken.IsCancellationRequested);
        Assert.Contains("search=plugin-42", searchRequest.Url);
    }

    [Fact]
    public async Task ExerciseAttemptsShuffleOptionsAndShowSpecificDistractorFeedback()
    {
        using var userData = new TemporaryUserData();
        const string exercisesJson = """
            [{"id":"test-1","title":"Test exercise","difficulty":"Beginner","scenario":"Review the evidence.","question":"What should the analyst do?","options":[{"text":"Use a parameterized query","feedback":"Parameters keep data separate from query syntax."},{"text":"Concatenate raw input","feedback":"Raw concatenation can turn input into executable query syntax."},{"text":"Remove spaces only","feedback":"Removing spaces does not prevent other query syntax."}],"correctAnswer":"Use a parameterized query","hint":"Treat input as data.","explanation":"Parameterized queries separate data from instructions."}]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/exercises", StringComparison.Ordinal)
                ? FakeApiHandler.JsonResponse(exercisesJson)
                : FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}")));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !viewModel.IsLoading && viewModel.SelectedExercise is not null);

        var correctOption = viewModel.AttemptOptions.Single(option => option.Text == "Use a parameterized query");
        var firstCorrectIndex = viewModel.AttemptOptions.IndexOf(correctOption);
        Assert.Equal(3, viewModel.AttemptOptions.Select(option => option.Text).Distinct().Count());

        var wrongOption = viewModel.AttemptOptions.First(option => option.Text == "Concatenate raw input");
        viewModel.SelectedAnswer = wrongOption;
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.Contains("Raw concatenation can turn input into executable query syntax.", viewModel.AnswerFeedback);

        viewModel.RetryAnswerCommand.Execute(null);
        var nextCorrectIndex = viewModel.AttemptOptions.IndexOf(
            viewModel.AttemptOptions.Single(option => option.Text == "Use a parameterized query"));

        Assert.NotEqual(firstCorrectIndex, nextCorrectIndex);
        Assert.Null(viewModel.SelectedAnswer);
        Assert.Contains(viewModel.SelectedExercise!.Options, option => option.Text == "Remove spaces only");

        viewModel.BeginAddModuleCommand.Execute(null);
        Assert.Equal("Beginner", viewModel.NewExerciseDifficulty);
        Assert.True(viewModel.IncludeGuide);
        Assert.True(viewModel.IncludePractice);
    }

    [Fact]
    public async Task MultiSelectOrderedAndArtifactExercisesEvaluateAndRetryCorrectly()
    {
        using var userData = new TemporaryUserData();
        const string exercisesJson = """
            [
              {"id":"multi","title":"Select evidence","difficulty":"Intermediate","scenario":"Review signals.","question":"Select all that apply.","exerciseType":"MultiSelect","options":[{"text":"Event ID","feedback":"Correlates records."},{"text":"Asset owner","feedback":"Establishes scope."},{"text":"Guess","feedback":"Not evidence."}],"correctAnswer":"Event ID || Asset owner","explanation":"Use authoritative correlated evidence."},
              {"id":"ordered","title":"Order response","difficulty":"Advanced","scenario":"Respond safely.","question":"Order the steps.","exerciseType":"OrderedSteps","options":[{"text":"Validate","feedback":"Confirm context."},{"text":"Scope","feedback":"Determine impact."},{"text":"Contain","feedback":"Limit impact."}],"correctAnswer":"Validate || Scope || Contain","explanation":"Validate before containment."},
              {"id":"artifact","title":"Analyze event","difficulty":"Beginner","scenario":"Inspect the event.","question":"What should be correlated?","exerciseType":"ArtifactAnalysis","artifactContent":"request_id=abc","options":[{"text":"Request ID","feedback":"Connects records."},{"text":"Color","feedback":"Not reliable evidence."}],"correctAnswer":"Request ID","explanation":"Use the request ID to correlate records."}
            ]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/exercises", StringComparison.Ordinal)
                ? FakeApiHandler.JsonResponse(exercisesJson)
                : FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}")));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !viewModel.IsLoading && viewModel.TrainingModules.Count == 3);

        viewModel.SelectedModule = viewModel.TrainingModules.Single(module => module.Key == "exercise:multi");
        viewModel.AttemptOptions.Single(option => option.Text == "Event ID").IsSelected = true;
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.True(viewModel.IsAnswerIncorrect);
        Assert.Contains("Asset owner", viewModel.AnswerFeedback);
        Assert.False(viewModel.IsSelectedExerciseCompleted);

        viewModel.RetryAnswerCommand.Execute(null);
        viewModel.AttemptOptions.Single(option => option.Text == "Event ID").IsSelected = true;
        viewModel.AttemptOptions.Single(option => option.Text == "Asset owner").IsSelected = true;
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.True(viewModel.IsSelectedExerciseCompleted);

        viewModel.SelectedModule = viewModel.TrainingModules.Single(module => module.Key == "exercise:ordered");
        var firstAttemptOrder = string.Join("|", viewModel.AttemptOptions.Select(option => option.Text));
        if (viewModel.AttemptOptions.Select(option => option.Text).SequenceEqual(["Validate", "Scope", "Contain"]))
            viewModel.AttemptOptions.Move(0, 2);
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.True(viewModel.IsAnswerIncorrect);
        viewModel.RetryAnswerCommand.Execute(null);
        Assert.NotEqual(firstAttemptOrder, string.Join("|", viewModel.AttemptOptions.Select(option => option.Text)));
        var expectedOrder = new[] { "Validate", "Scope", "Contain" };
        for (var index = 0; index < expectedOrder.Length; index++)
        {
            var currentIndex = viewModel.AttemptOptions.IndexOf(viewModel.AttemptOptions.Single(option => option.Text == expectedOrder[index]));
            while (currentIndex > index)
            {
                viewModel.MoveStepUpCommand.Execute(viewModel.AttemptOptions[currentIndex]);
                currentIndex--;
            }
        }
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.True(viewModel.IsSelectedExerciseCompleted);

        viewModel.SelectedModule = viewModel.TrainingModules.Single(module => module.Key == "exercise:artifact");
        Assert.True(viewModel.HasArtifactContent);
        viewModel.SelectedAnswer = viewModel.AttemptOptions.Single(option => option.Text == "Request ID");
        viewModel.CheckAnswerCommand.Execute(null);
        Assert.True(viewModel.IsSelectedExerciseCompleted);
    }

    [Fact]
    public async Task LinkedExerciseSwitcherTracksSelectionAcrossExercisesInOneModule()
    {
        using var userData = new TemporaryUserData();
        const string tutorialsJson = """
            {"tutorials":[{"id":1,"title":"SOC-01 Alert triage","description":"Guide summary","stepByStepInstructions":"Detailed guide","relationalTags":"SOC-01"}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [
              {"id":"triage-1","tutorialId":1,"relatedTutorialTitle":"SOC-01 Alert triage","title":"Validate the alert","difficulty":"Beginner","scenario":"Review the alert.","question":"What is the first step?","options":[{"text":"Validate source","feedback":"Confirms the signal."},{"text":"Close immediately","feedback":"Leaves the alert unverified."}],"correctAnswer":"Validate source","explanation":"Validate before disposition."},
              {"id":"triage-2","tutorialId":1,"relatedTutorialTitle":"SOC-01 Alert triage","title":"Correlate telemetry","difficulty":"Beginner","scenario":"Review independent records.","question":"What should be correlated?","options":[{"text":"Request ID","feedback":"Connects source records."},{"text":"Display color","feedback":"Not evidence."}],"correctAnswer":"Request ID","explanation":"Correlate independent evidence."}
            ]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" => FakeApiHandler.JsonResponse(exercisesJson),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !viewModel.IsLoading && !information.IsTutorialLoading && viewModel.TrainingModules.Count == 1);
        viewModel.SelectedModule = viewModel.TrainingModules.Single();

        Assert.True(viewModel.SelectedModule!.HasMultipleExercises);
        Assert.Equal(2, viewModel.PracticeExerciseChoices.Count);
        Assert.Equal(viewModel.SelectedExercise?.Id, viewModel.PracticeExerciseChoices.Single(choice => choice.IsSelected).Id);
        var nextChoice = viewModel.PracticeExerciseChoices.Single(choice => !choice.IsSelected);
        nextChoice.SelectCommand.Execute(nextChoice.Id);

        Assert.Equal(nextChoice.Id, viewModel.SelectedExercise?.Id);
        Assert.Equal(nextChoice.Id, viewModel.PracticeExerciseChoices.Single(choice => choice.IsSelected).Id);
    }

    [Fact]
    public async Task GenerateModuleWithAiCommandAddsAndSelectsTheCreatedModule()
    {
        using var userData = new TemporaryUserData();
        const string exercisesJson = """
            [{"id":"generated-exercise","title":"Investigate a new alert","difficulty":"Intermediate","scenario":"A new alert arrives.","question":"What is next?","exerciseType":"SingleChoice","options":[{"text":"Correlate the event","feedback":"Uses authoritative telemetry."},{"text":"Guess","feedback":"Insufficient evidence."}],"correctAnswer":"Correlate the event","explanation":"Correlate first.","tutorialId":99,"relatedTutorialTitle":"Generated SOC guide"}]
            """;
        const string tutorialsJson = """
            {"tutorials":[{"id":99,"title":"Generated SOC guide","description":"A focused guide.","stepByStepInstructions":"Validate, then correlate.","relationalTags":"SOC-GENERATED","linkedExercises":[{"id":"generated-exercise","title":"Investigate a new alert","difficulty":"Intermediate"}]}],"matchNotice":null}
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/tutorials/generate-module" => FakeApiHandler.JsonResponse("{\"tutorialId\":99}"),
            "/api/tutorials" => FakeApiHandler.JsonResponse(tutorialsJson),
            "/api/exercises" => FakeApiHandler.JsonResponse(exercisesJson),
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
        }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !viewModel.IsLoading && !information.IsTutorialLoading);
        viewModel.GeneratorTopic = "CVE alert validation";
        viewModel.GeneratorDifficulty = "Advanced";

        await viewModel.GenerateModuleWithAiCommand.ExecuteAsync(null);

        var request = await ReadRequestUntilAsync(handler, item => item.Url.StartsWith("/api/tutorials/generate-module", StringComparison.Ordinal));
        Assert.Contains("CVE alert validation", request.Body);
        Assert.Contains("Advanced", request.Body);
        Assert.Equal("tutorial:99", viewModel.SelectedModule?.Key);
        Assert.Equal("generated-exercise", viewModel.SelectedExercise?.Id);
        Assert.False(viewModel.IsGeneratorOpen);
    }

    [Fact]
    public async Task HomeCanGenerateATrainingModuleForTheSelectedFinding()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/dashboard/summary" => FakeApiHandler.JsonResponse(DashboardWithFinding("Active")),
            "/api/tutorials" => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":\"No direct match\"}"),
            "/api/tutorials/generate-module" => FakeApiHandler.JsonResponse("{\"tutorialId\":77}"),
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
        }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.Tickets.Count == 1);
        viewModel.SelectedTicket = viewModel.Tickets[0];
        await WaitUntilAsync(() => !viewModel.IsRelatedLearningPreviewLoading);
        int? generatedTutorialId = null;
        viewModel.GeneratedTrainingModule += id => generatedTutorialId = id;

        await viewModel.GenerateRelatedModuleWithAiCommand.ExecuteAsync(null);

        var request = await ReadRequestUntilAsync(handler, item => item.Url.StartsWith("/api/tutorials/generate-module", StringComparison.Ordinal));
        Assert.Contains("CVE-2026-1234", request.Body);
        Assert.Contains("\"vulnerabilityId\":1", request.Body);
        Assert.Equal(77, generatedTutorialId);
        Assert.Contains("Module generated and saved", viewModel.RelatedModuleGenerationMessage);
    }

    [Fact]
    public async Task InspectorSwitchesHostEvidenceAndBulkTriageUpdatesAllInstances()
    {
        using var userData = new TemporaryUserData();
        const string aggregatedDashboard = """
            {"vulnerabilities":[{"id":1,"representativeId":1,"pluginId":"500","pluginName":"Example","cve":"CVE-2025-5000","highestSeverity":"High","aggregateStatus":"Partially Remediated (1/2)","affectedHostCount":2,"activeHostCount":1,"remediatedHostCount":1,"host":"web-01","description":"Finding description","remediation":"Apply the vendor update","hosts":[{"id":1,"host":"web-01","severity":"High","status":"Active","evidence":"web-01 evidence"},{"id":2,"host":"web-02","severity":"High","status":"Remediated","evidence":"web-02 evidence","triageNote":"Verified"}]}],"counts":{"severe":0,"high":1,"medium":0,"low":0,"info":0,"unknown":0,"total":1},"page":1,"pageSize":50,"filteredCount":1}
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/dashboard/summary" => FakeApiHandler.JsonResponse(aggregatedDashboard),
            "/api/tutorials" => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}"),
            "/api/vulnerabilities/bulk-status" when request.Method == HttpMethod.Put =>
                new HttpResponseMessage(System.Net.HttpStatusCode.OK),
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
        }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root);
        await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.Tickets.Count == 1);
        viewModel.SelectedTicket = viewModel.Tickets[0];

        Assert.True(viewModel.HasMultipleAffectedHosts);
        Assert.Equal("web-01 evidence", viewModel.SelectedEvidence);
        viewModel.SelectedHostFinding = viewModel.SelectedTicket!.Hosts.Single(host => host.Host == "web-02");
        Assert.Equal("web-02 evidence", viewModel.SelectedEvidence);
        Assert.Equal("Remediated", viewModel.SelectedDisposition);
        viewModel.TriageScope = "All affected hosts";
        viewModel.SelectedDisposition = "Remediated";
        viewModel.TriageNote = "Verified on every affected host.";

        await viewModel.SaveTriageCommand.ExecuteAsync(null);

        var request = await ReadRequestUntilAsync(handler, item => item.Url.StartsWith("/api/vulnerabilities/bulk-status", StringComparison.Ordinal));
        Assert.Contains("\"vulnerabilityIds\":[1,2]", request.Body);
        Assert.Contains("\"status\":\"Remediated\"", request.Body);
        Assert.Contains("Verified on every affected host.", request.Body);
        Assert.Contains("2 affected hosts", viewModel.StatusMessage);
    }

    [Fact]
    public async Task TrainingModulesCanBeSortedInBothNameDirections()
    {
        using var userData = new TemporaryUserData();
        const string tutorialsJson = """
            {"tutorials":[
              {"id":1,"title":"Zulu guide","description":"","stepByStepInstructions":"","relationalTags":""},
              {"id":2,"title":"Alpha guide","description":"","stepByStepInstructions":"","relationalTags":""}],"matchNotice":null}
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" => FakeApiHandler.JsonResponse("[]"),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading && viewModel.TrainingModules.Count == 2);

        Assert.Equal("Alpha guide", viewModel.TrainingModules[0].Title);
        Assert.Equal("Title ↑", viewModel.ModuleSortButtonText);

        viewModel.ToggleModuleSortCommand.Execute(null);

        Assert.Equal("Zulu guide", viewModel.TrainingModules[0].Title);
        Assert.Equal("Title ↓", viewModel.ModuleSortButtonText);
    }

    [Fact]
    public async Task SettingsCanDeleteAllPracticeModulesAndRequestsTrainingRefresh()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler((_, _, _) => Task.FromResult(
            FakeApiHandler.JsonResponse("{\"deletedExercises\":3,\"deletedTutorials\":2}")));
        var settings = new SettingsPageViewModel(CreateApiClient(handler), userData.Root);
        var refreshCount = 0;
        settings.TrainingContentChanged += (_, _) => refreshCount++;

        settings.RequestClearPracticeModulesCommand.Execute(null);
        Assert.True(settings.IsClearPracticeModulesConfirmationPending);
        await settings.ConfirmClearPracticeModulesCommand.ExecuteAsync(null);

        var request = await handler.ReadRequestAsync();
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/api/tutorials/modules", request.Url);
        Assert.Equal(1, refreshCount);
        Assert.False(settings.IsClearPracticeModulesConfirmationPending);
        Assert.Equal("Deleted 3 practice exercises and 2 reference guides.", settings.StatusMessage);
    }

    [Fact]
    public async Task UnifiedModuleEditorUpdatesTheGuideAndItsLinkedExercise()
    {
        using var userData = new TemporaryUserData();
        const string tutorialsJson = """
            {"tutorials":[{"id":42,"title":"A05: Injection guide","description":"Old summary","stepByStepInstructions":"Old steps","relationalTags":"A05,Injection"}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [{"id":"A05","title":"Old module title","difficulty":"Beginner","scenario":"Old scenario","question":"Old question","options":[{"text":"Bind parameters","feedback":"Separates data."},{"text":"Concatenate input","feedback":"Changes query syntax."}],"correctAnswer":"Bind parameters","hint":"Old hint","explanation":"Old explanation.","tutorialId":42,"relatedTutorialTitle":"A05: Injection guide"}]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse(exercisesJson),
                "/api/tutorials/42" when request.Method == HttpMethod.Put => new HttpResponseMessage(System.Net.HttpStatusCode.OK),
                "/api/exercises/A05" when request.Method == HttpMethod.Put => new HttpResponseMessage(System.Net.HttpStatusCode.OK),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading && viewModel.TrainingModules.Count == 1);

        viewModel.EditSelectedModuleCommand.Execute(null);
        Assert.True(viewModel.IncludeGuide);
        Assert.True(viewModel.IncludePractice);
        Assert.Equal("Old summary", viewModel.ModuleSummary);
        viewModel.NewExerciseTitle = "Updated A05 module";
        viewModel.ModuleSummary = "Updated safe input guidance.";
        viewModel.NewExerciseScenario = "A service builds a search query.";

        await viewModel.SaveModuleCommand.ExecuteAsync(null);

        var tutorialUpdate = await ReadRequestUntilAsync(handler, request => request.Method == HttpMethod.Put && request.Url == "/api/tutorials/42");
        var exerciseUpdate = await ReadRequestUntilAsync(handler, request => request.Method == HttpMethod.Put && request.Url == "/api/exercises/A05");
        Assert.Contains("Updated A05 module", tutorialUpdate.Body, StringComparison.Ordinal);
        Assert.Contains("Updated safe input guidance.", tutorialUpdate.Body, StringComparison.Ordinal);
        Assert.Contains("Updated A05 module", exerciseUpdate.Body, StringComparison.Ordinal);
        Assert.Contains("A service builds a search query.", exerciseUpdate.Body, StringComparison.Ordinal);
        Assert.Contains("\"tutorialId\":42", exerciseUpdate.Body, StringComparison.Ordinal);
        Assert.False(viewModel.IsModuleEditorOpen);
    }

    [Fact]
    public async Task UnifiedModuleCreationLinksTheNewGuideAndPracticeInOneFlow()
    {
        using var userData = new TemporaryUserData();
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse("{\"tutorials\":[],\"matchNotice\":null}"),
                "/api/exercises" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse("[]"),
                "/api/tutorials" when request.Method == HttpMethod.Post => FakeApiHandler.JsonResponse("{\"id\":77,\"title\":\"A05 training module\"}"),
                "/api/exercises" when request.Method == HttpMethod.Post => new HttpResponseMessage(System.Net.HttpStatusCode.Created),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading);

        viewModel.BeginAddModuleCommand.Execute(null);
        viewModel.NewExerciseTitle = "A05 training module";
        viewModel.ModuleTags = "A05,Injection";
        viewModel.ModuleSummary = "Keep input separate from query syntax.";
        viewModel.ModuleReferenceSteps = "1. Use parameters.";
        viewModel.NewExerciseScenario = "An endpoint builds a search query.";
        viewModel.NewExerciseQuestion = "How should it handle input?";
        viewModel.NewOptionOne = "Use parameters";
        viewModel.NewOptionOneFeedback = "Separates data from syntax.";
        viewModel.NewOptionTwo = "Concatenate input";
        viewModel.NewOptionTwoFeedback = "Allows input to change query syntax.";
        viewModel.NewCorrectAnswer = "Use parameters";
        viewModel.NewExerciseExplanation = "Parameters keep values out of the query structure.";

        await viewModel.SaveModuleCommand.ExecuteAsync(null);

        var tutorialCreate = await ReadRequestUntilAsync(handler, request => request.Method == HttpMethod.Post && request.Url == "/api/tutorials");
        var exerciseCreate = await ReadRequestUntilAsync(handler, request => request.Method == HttpMethod.Post && request.Url == "/api/exercises");
        Assert.Contains("A05,Injection", tutorialCreate.Body, StringComparison.Ordinal);
        Assert.Contains("\"tutorialId\":77", exerciseCreate.Body, StringComparison.Ordinal);
        Assert.False(viewModel.IsModuleEditorOpen);
        Assert.Empty(viewModel.ErrorMessage);
    }

    [Fact]
    public async Task UnifiedModuleDeleteUsesOneApiActionForGuideAndLinkedPractice()
    {
        using var userData = new TemporaryUserData();
        const string tutorialsJson = """
            {"tutorials":[{"id":42,"title":"A05: Injection guide","description":"Summary","stepByStepInstructions":"1. Use parameters.","relationalTags":"A05"}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [{"id":"A05","title":"A05 practice","difficulty":"Beginner","scenario":"Scenario","question":"Question?","options":[{"text":"Safe","feedback":"Safe."},{"text":"Unsafe","feedback":"Unsafe."}],"correctAnswer":"Safe","hint":"Hint","explanation":"Explanation.","tutorialId":42,"relatedTutorialTitle":"A05: Injection guide"}]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" when request.Method == HttpMethod.Get => FakeApiHandler.JsonResponse(exercisesJson),
                "/api/tutorials/42/module" when request.Method == HttpMethod.Delete => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading && viewModel.SelectedModule is not null);

        viewModel.RequestDeleteSelectedCommand.Execute(null);
        Assert.True(viewModel.IsDeleteConfirmationPending);
        await viewModel.ConfirmDeleteSelectedCommand.ExecuteAsync(null);

        var deletion = await ReadRequestUntilAsync(handler, request => request.Method == HttpMethod.Delete);
        Assert.Equal("/api/tutorials/42/module", deletion.Url);
        Assert.False(viewModel.IsDeleteConfirmationPending);
    }

    [Fact]
    public async Task RelatedFindingHandoffOpensMatchedGuideAndExerciseWithAllDifficultiesVisible()
    {
        using var userData = new TemporaryUserData();
        const string dashboardJson = """
            {"vulnerabilities":[],"counts":{"severe":0,"high":0,"medium":0,"low":0,"info":0,"unknown":0,"total":0},"page":1,"pageSize":50,"filteredCount":0}
            """;
        const string tutorialsJson = """
            {"tutorials":[{"id":42,"title":"A05: Injection guide","description":"Keep input separate from query syntax.","stepByStepInstructions":"1. Identify query inputs.\n2. Use parameters.","relationalTags":"A05,Injection,CVE-2026-1234","matchType":"Direct CVE Match","matchReason":"Tagged with CVE-2026-1234.","linkedExercises":[{"id":"A05","title":"A05: Parameterized queries","difficulty":"Advanced"}]}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [{"id":"A05","title":"A05: Parameterized queries","difficulty":"Advanced","scenario":"An endpoint searches records.","question":"How should it handle input?","options":[{"text":"Use parameters","feedback":"Separates data from syntax."},{"text":"Concatenate input","feedback":"Allows input to alter syntax."}],"correctAnswer":"Use parameters","hint":"Treat input as data.","explanation":"Parameters separate data and query instructions.","tutorialId":42,"relatedTutorialTitle":"A05: Injection guide"}]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/dashboard/summary" => FakeApiHandler.JsonResponse(dashboardJson),
                "/api/tutorials" => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" => FakeApiHandler.JsonResponse(exercisesJson),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var main = new MainViewModel(CreateApiClient(handler), userData.Root);
        await WaitUntilAsync(() => !main.InformationVm.IsTutorialLoading && !main.ExercisesVm.IsLoading &&
                                  main.ExercisesVm.TrainingModules.Count > 0);

        main.HomeVm.SelectedTicket = new Ticket(
            "1", "SQL injection", "100", "SQL injection", "CVE-2026-1234",
            "High", "Active", "training-host", "Input is included in a query.", null, null, null, new Thickness(0));
        main.HomeVm.ViewRelatedTutorialsCommand.Execute(null);
        await WaitUntilAsync(() => main.CurrentPage == "Exercises" &&
                                  main.ExercisesVm.SelectedModule?.Key == "tutorial:42" &&
                                  main.ExercisesVm.SelectedExercise?.Id == "A05");

        Assert.Equal("All", main.ExercisesVm.SelectedDifficulty);
        Assert.Equal("tutorial:42", main.ExercisesVm.SelectedModule!.Key);
        Assert.Equal("A05", main.ExercisesVm.SelectedExercise!.Id);
        Assert.Equal("A05: Injection guide", main.ExercisesVm.SelectedModule.TutorialTitle);
    }

    [Fact]
    public async Task RelatedLearningKeepsAllModulesVisibleAndSelectsTheCveMatch()
    {
        using var userData = new TemporaryUserData();
        const string allTutorialsJson = """
            {"tutorials":[
              {"id":41,"title":"SOC-01 Alert Triage","description":"Triage alerts.","stepByStepInstructions":"Review evidence.","relationalTags":"SOC-01","matchType":"General OWASP Reference","matchReason":"General guidance."},
              {"id":42,"title":"A05: Injection guide","description":"Keep input separate from query syntax.","stepByStepInstructions":"Use parameters.","relationalTags":"A05,CVE-2026-1234","matchType":"General OWASP Reference","matchReason":"General guidance."}
            ],"matchNotice":null}
            """;
        const string matchedTutorialJson = """
            {"tutorials":[{"id":42,"title":"A05: Injection guide","description":"Keep input separate from query syntax.","stepByStepInstructions":"Use parameters.","relationalTags":"A05,CVE-2026-1234","matchType":"Direct CVE Match","matchReason":"Tagged with CVE-2026-1234."}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [
              {"id":"SOC-01","title":"Alert triage","difficulty":"Beginner","scenario":"Review an alert.","question":"What is next?","options":[{"text":"Correlate","feedback":"Uses evidence."},{"text":"Guess","feedback":"Insufficient."}],"correctAnswer":"Correlate","explanation":"Correlate evidence.","tutorialId":41,"relatedTutorialTitle":"SOC-01 Alert Triage"},
              {"id":"A05","title":"Injection triage","difficulty":"Advanced","scenario":"Review a request.","question":"What is safe?","options":[{"text":"Use parameters","feedback":"Separates data."},{"text":"Concatenate","feedback":"Unsafe."}],"correctAnswer":"Use parameters","explanation":"Parameters are safer.","tutorialId":42,"relatedTutorialTitle":"A05: Injection guide"}
            ]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" => FakeApiHandler.JsonResponse(
                    request.RequestUri.Query.Contains("CVE-2026-1234", StringComparison.OrdinalIgnoreCase) ||
                    request.RequestUri.Query.Contains("tag=A05", StringComparison.OrdinalIgnoreCase)
                        ? matchedTutorialJson
                        : allTutorialsJson),
                "/api/exercises" => FakeApiHandler.JsonResponse(exercisesJson),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading && viewModel.TrainingModules.Count == 2);

        await viewModel.OpenRelatedLearningAsync(CreateFindingTicket());
        await WaitUntilAsync(() => !information.IsTutorialLoading &&
                                   viewModel.TrainingModules.Count == 2 &&
                                   viewModel.SelectedModule?.Key == "tutorial:42");

        Assert.Equal(2, information.Tutorials.Count);
        Assert.Equal(2, viewModel.TrainingModules.Count);
        Assert.Equal("Direct CVE Match", viewModel.SelectedModule?.MatchType);
        Assert.Equal("Tagged with CVE-2026-1234.", viewModel.SelectedModule?.MatchReason);
    }

    [Fact]
    public async Task MixedDifficultyFilterKeepsAllExercisesFromMixedModules()
    {
        using var userData = new TemporaryUserData();
        const string tutorialsJson = """
            {"tutorials":[{"id":42,"title":"A05: Injection guide","description":"Input safety.","stepByStepInstructions":"Use parameters.","relationalTags":"A05"}],"matchNotice":null}
            """;
        const string exercisesJson = """
            [
              {"id":"A05-B","title":"Beginner injection practice","difficulty":"Beginner","scenario":"Scenario.","question":"Question?","options":[{"text":"Safe","feedback":"Safe."},{"text":"Unsafe","feedback":"Unsafe."}],"correctAnswer":"Safe","explanation":"Explanation.","tutorialId":42},
              {"id":"A05-A","title":"Advanced injection practice","difficulty":"Advanced","scenario":"Scenario.","question":"Question?","options":[{"text":"Safe","feedback":"Safe."},{"text":"Unsafe","feedback":"Unsafe."}],"correctAnswer":"Safe","explanation":"Explanation.","tutorialId":42},
              {"id":"SOC-01","title":"Standalone triage","difficulty":"Intermediate","scenario":"Scenario.","question":"Question?","options":[{"text":"Safe","feedback":"Safe."},{"text":"Unsafe","feedback":"Unsafe."}],"correctAnswer":"Safe","explanation":"Explanation."}
            ]
            """;
        var handler = new FakeApiHandler((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tutorials" => FakeApiHandler.JsonResponse(tutorialsJson),
                "/api/exercises" => FakeApiHandler.JsonResponse(exercisesJson),
                _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            }));
        var api = CreateApiClient(handler);
        var settings = new SettingsPageViewModel(api, userData.Root);
        var information = new InfomationPageViewModel(api, Path.Combine(userData.Root, "notes.txt"));
        var viewModel = new ExercisesPageViewModel(api, settings, information, userData.Root);
        await WaitUntilAsync(() => !information.IsTutorialLoading && !viewModel.IsLoading && viewModel.TrainingModules.Count > 0);

        viewModel.SelectedDifficulty = "Mixed";

        var module = Assert.Single(viewModel.TrainingModules);
        Assert.Equal("Mixed", module.Difficulty);
        Assert.Equal(new[] { "A05-A", "A05-B" }, module.Exercises.Select(exercise => exercise.Id).OrderBy(id => id));
        Assert.All(module.Exercises, exercise => Assert.Contains(viewModel.Exercises, item => item.Id == exercise.Id));
    }

    private static (ApiClient Api, SettingsPageViewModel Settings) CreateEmptyApiAndSettings(string localDataDirectory)
    {
        var api = CreateApiClient(new FakeApiHandler((_, _, _) => Task.FromResult(
            FakeApiHandler.JsonResponse(EmptyDashboard))));
        return (api, new SettingsPageViewModel(api, localDataDirectory));
    }

    private static Ticket CreateFindingTicket() => new(
        "1", "SQL injection finding", "42", "SQL injection finding", "CVE-2026-1234",
        "High", "Active", "training-host", "Description", "Evidence", "Remediation", "Note",
        new Thickness(0));

    private static ApiClient CreateApiClient(HttpMessageHandler handler) => new(new HttpClient(handler)
    {
        BaseAddress = new Uri("http://localhost/")
    });

    private static HttpResponseMessage SaveAndRespond(Action save)
    {
        save();
        return new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
    }

    private static string DashboardWithFinding(string status) => $$"""
        {"vulnerabilities":[{"id":1,"pluginId":"42","pluginName":"SQL injection","cve":"CVE-2026-1234","severity":"High","status":"{{status}}","host":"training-host"}],"counts":{"severe":0,"high":1,"medium":0,"low":0,"info":0,"unknown":0,"total":1},"page":1,"pageSize":50,"filteredCount":1}
        """;

    private static string DashboardWithFindingAndNote(string status, string note) => $$"""
        {"vulnerabilities":[{"id":1,"pluginId":"42","pluginName":"SQL injection","cve":"CVE-2026-1234","severity":"High","status":"{{status}}","host":"training-host","triageNote":"{{note}}"}],"counts":{"severe":0,"high":1,"medium":0,"low":0,"info":0,"unknown":0,"total":1},"page":1,"pageSize":50,"filteredCount":1}
        """;

    private const string DashboardPageOne = """
        {"vulnerabilities":[{"id":1,"pluginId":"42","pluginName":"SQL injection finding","cve":"CVE-2026-1234","severity":"High","status":"Active","host":"training-host","triageNote":"Original note"}],"counts":{"severe":0,"high":1,"medium":0,"low":0,"info":0,"unknown":0,"total":51},"page":1,"pageSize":50,"filteredCount":51}
        """;

    private const string DashboardPageTwo = """
        {"vulnerabilities":[{"id":2,"pluginId":"43","pluginName":"Second finding","cve":"CVE-2026-1235","severity":"Medium","status":"Active","host":"training-host-2"}],"counts":{"severe":0,"high":1,"medium":1,"low":0,"info":0,"unknown":0,"total":51},"page":2,"pageSize":50,"filteredCount":51}
        """;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private static async Task<ObservedRequest> ReadRequestUntilAsync(
        FakeApiHandler handler,
        Func<ObservedRequest, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var request = await handler.ReadRequestAsync(timeout.Token);
            if (predicate(request))
                return request;
        }
    }
}

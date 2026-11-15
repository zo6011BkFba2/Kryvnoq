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
        Assert.Contains("status=Active", currentRequest.Url);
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
        Assert.Equal("Raw concatenation can turn input into executable query syntax.", viewModel.AnswerFeedback);

        viewModel.RetryAnswerCommand.Execute(null);
        var nextCorrectIndex = viewModel.AttemptOptions.IndexOf(
            viewModel.AttemptOptions.Single(option => option.Text == "Use a parameterized query"));

        Assert.NotEqual(firstCorrectIndex, nextCorrectIndex);
        Assert.Null(viewModel.SelectedAnswer);
        Assert.Contains(viewModel.SelectedExercise!.Options, option => option.Text == "Remove spaces only");

        viewModel.BeginAddExerciseCommand.Execute(null);
        Assert.Equal("Beginner", viewModel.NewExerciseDifficulty);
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

    private static ApiClient CreateApiClient(HttpMessageHandler handler) => new(new HttpClient(handler)
    {
        BaseAddress = new Uri("http://localhost/")
    });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }
}

using KnowledgeBase.Agent.Conversations;
using KnowledgeBase.Agent.Diagnostics;
using KnowledgeBase.Agent.Events;
using KnowledgeBase.Agent.Facts;
using KnowledgeBase.Agent.Facts.Watchers;
using KnowledgeBase.Agent.Files;
using KnowledgeBase.Agent.Health;
using KnowledgeBase.Agent.Notes;
using KnowledgeBase.Agent.Notes.Watchers;
using KnowledgeBase.Agent.OpenApi;
using KnowledgeBase.Agent.Research;
using KnowledgeBase.Agent.Research.Commands;
using KnowledgeBase.Agent.Review;
using KnowledgeBase.Agent.Review.Watchers;
using KnowledgeBase.Agent.Runs;
using KnowledgeBase.Agent.Status;
using KnowledgeBase.Agent.Wiki.Commands;
using KnowledgeBase.Agent.Wiki.Jobs;
using KnowledgeBase.Agent.Wiki.Tools;
using KnowledgeBase.Agent.Wiki.Versioning;

namespace KnowledgeBase.Agent.Wiki;

internal static class WikiDependencyInjection
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddWiki() => builder
            .AddConversations()
            .AddFacts()
            .AddFileOperations()
            .AddHandlers()
            .AddJobs()
            .AddLogs()
            .AddNotes()
            .AddResearch()
            .AddRuns()
            .AddTools()
            .AddReview()
            .AddSettings()
            .AddStatus()
            .AddWikiVersioning();

        private WebApplicationBuilder AddSettings()
        {
            IConfigurationSection settingsSection = builder.Configuration
                .GetSection(WikiConfigurationSettings.SectionName);
            builder.Services.Configure<WikiConfigurationSettings>(settingsSection);

            return builder;
        }

        private WebApplicationBuilder AddHandlers()
        {
            builder.Services
                .AddSingleton<WikiLock>()
                .AddSingleton<WikiPaths>()
                .AddSingleton<InitializeWikiStructureCommandHandler>()
                .AddSingleton<RecordWikiNoteProcessedCommandHandler>();

            return builder;
        }
    }

    extension(WebApplication app)
    {
        /// <summary>
        /// Prepares the directory structure, starts the pipeline watchers and maps the API. Returns the API route group
        /// so callers can apply cross-cutting policies such as authorization. While the build generates the OpenAPI
        /// document only the API is mapped.
        /// </summary>
        public RouteGroupBuilder UseWiki()
        {
            if (!OpenApiDocumentGeneration.IsActive)
            {
                app.StartPipeline();
            }

            app.MapHealthEndpoints();

            RouteGroupBuilder api = app.MapGroup("api");
            api
                .MapConversationEndpoints()
                .MapEventEndpoints()
                .MapLogsEndpoints()
                .MapNotesEndpoints()
                .MapResearchEndpoints()
                .MapReviewEndpoints()
                .MapRunEndpoints()
                .MapStatusEndpoints()
                .MapWikiEndpoints();

            return api;
        }

        private void StartPipeline()
        {
            app.Services
                .GetRequiredService<InitializeWikiStructureCommandHandler>()
                .Handle(new InitializeWikiStructureCommand(), CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            // Once the logs directory exists, so the history of earlier runs is on the Logs page from the start.
            app.UseLogs();

            // Before the watchers start, so notes are processed with the people already in the wiki denied. A failure is
            // logged and retried on the next start.
            app.Services
                .GetRequiredService<SeedDenyListFromPeopleCommandHandler>()
                .Handle(new SeedDenyListFromPeopleCommand(), CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            // Before the watchers start, so the runs they trigger find the existing topics known. A failure is logged and
            // retried on the next start.
            app.Services
                .GetRequiredService<DiscoverTopicsCommandHandler>()
                .Handle(new DiscoverTopicsCommand(), CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            app.Services
                .GetRequiredService<IAgentRunStore>()
                .FailInterruptedRunsAsync(CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            app.Services
                .GetRequiredService<ChangeNotifier>()
                .Start();

            app.Services
                .GetRequiredService<NoteWatcher>()
                .Register();

            app.Services
                .GetRequiredService<FactWatcher>()
                .Register();

            app.Services
                .GetRequiredService<ReviewRequestWatcher>()
                .Register();

            app.Services
                .GetRequiredService<OpenFindingsWatcher>()
                .Register();
        }
    }
}

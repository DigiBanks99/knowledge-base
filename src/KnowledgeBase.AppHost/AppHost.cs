using System.Runtime.InteropServices;

using Aspire.Hosting.Docker.Resources.ServiceNodes;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Publishing;

const int ApiPort = 7321;
const int RedisPort = 7322;
const int DashboardPort = 7323;
const int DashboardOtlpPort = 7324;
const int SearxngPort = 7325;
const string ContainerWikiRoot = "/data";
const string ContainerWikiBackupKeyDirectory = "/run/wiki-backup";

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

string[] agents = ["FactFinder", "ThreadWeaver", "Reviewer", "Editor", "Librarian", "Pleb", "Clerk"];

IResourceBuilder<ParameterResource> rootDirectory = builder
    .AddParameter("WikiRootDirectory");
IResourceBuilder<ParameterResource> apiKey = builder
    .AddParameter("AnthropicApiKey", true);
// The model is the provider's, not the agent's, so an agent can be switched between providers on the settings page.
IResourceBuilder<ParameterResource> anthropicModel = builder
    .AddParameter("AnthropicModel");

// Sign-in with Entra ID (the app registration's directory, application id and a client secret).
IResourceBuilder<ParameterResource> entraTenantId = builder
    .AddParameter("EntraTenantId");
IResourceBuilder<ParameterResource> entraClientId = builder
    .AddParameter("EntraClientId");
IResourceBuilder<ParameterResource>? entraApplicationIdUri = OptionalParameter("EntraApplicationIdUri");
IResourceBuilder<ParameterResource> entraClientSecret = builder
    .AddParameter("EntraClientSecret", secret: true);

// An OpenAI-compatible server (such as llama.cpp's llama-server) for agents whose provider is OpenAICompatible.
IResourceBuilder<ParameterResource> openAICompatibleEndpoint = builder
    .AddParameter("OpenAICompatibleEndpoint");
IResourceBuilder<ParameterResource>? openAICompatibleApiKey =
    OptionalParameter("OpenAICompatibleApiKey", secret: true);
IResourceBuilder<ParameterResource> openAICompatibleModel = builder
    .AddParameter("OpenAICompatibleModel");

// The research Keeper: a decision model on the same llama-server (in router mode, the preset's section name), the
// probabilities it needs to keep a result or flag an injection, and how many calls one cycle may make.
IResourceBuilder<ParameterResource> keeperModel = builder
    .AddParameter("KeeperModel");
IResourceBuilder<ParameterResource> keepThreshold = builder
    .AddParameter("ResearchKeepThreshold");
IResourceBuilder<ParameterResource> injectionThreshold = builder
    .AddParameter("ResearchInjectionThreshold");
IResourceBuilder<ParameterResource> keeperCallsPerCycle = builder
    .AddParameter("KeeperCallsPerCycle");

// An optional private repository the wiki's history is pushed to over SSH, and the folder on the host holding its
// deploy key and pinned host keys. Neither is secret: the key itself never leaves that folder.
IResourceBuilder<ParameterResource>? wikiBackupRemote = OptionalParameter("WikiBackupRemote");
IResourceBuilder<ParameterResource>? wikiBackupKeyDirectory = OptionalParameter("WikiBackupKeyDirectory");

// Optional keys for SearXNG's API engines (Brave Search and Marginalia). They go to the searxng container only; an
// empty key leaves its engine unloaded and research carries on with the others.
IResourceBuilder<ParameterResource>? braveApiKey = OptionalParameter("BraveApiKey", secret: true);
IResourceBuilder<ParameterResource>? marginaliaApiKey = OptionalParameter("MarginaliaApiKey", secret: true);

// Deployed with Docker Compose to a single machine, where a Cloudflare tunnel forwards to the API on loopback. Nothing
// is published beyond loopback; the dashboard is reached over an SSH tunnel.
builder.AddDockerComposeEnvironment("compose")
    .WithDashboard(dashboard => dashboard
        .PublishAsDockerComposeService((_, service) =>
        {
            service.Ports = [$"127.0.0.1:{DashboardPort}:18888", $"127.0.0.1:{DashboardOtlpPort}:18889"];
            service.Restart = "unless-stopped";
        }));

IResourceBuilder<RedisResource> cache = builder
    .AddRedis("cache")
    .PublishAsDockerComposeService((_, service) =>
    {
        service.Ports = [$"127.0.0.1:{RedisPort}:6379"];
        service.Restart = "unless-stopped";
    });

// The metasearch instance the research cycle queries, built from the pinned image and settings in ./searxng. Its secret
// is generated like Redis's password. The engines' keys are set when the container starts (see searxng/entrypoint.sh).
ParameterResource searxngSecret = ParameterResourceBuilderExtensions
    .CreateDefaultPasswordParameter(builder, "searxng-secret", special: false);
IResourceBuilder<ContainerResource> searxng = builder
    .AddDockerfile("searxng", "searxng")
    .WithHttpEndpoint(targetPort: 8080)
    .WithEnvironment(context => context.EnvironmentVariables["SEARXNG_SECRET"] = searxngSecret)
    .PublishAsDockerComposeService((_, service) =>
    {
        service.Ports = [$"127.0.0.1:{SearxngPort}:8080"];
        service.Restart = "unless-stopped";
    });
WithOptionalEnvironment(searxng, "BRAVE_API_KEY", braveApiKey);
WithOptionalEnvironment(searxng, "MARGINALIA_API_KEY", marginaliaApiKey);

// Project resources v2 (built and launched like any other executable) are still experimental.
#pragma warning disable ASPIREDOTNETPROJECT001
IResourceBuilder<DotnetProjectResource> api = builder
    .AddDotnetProject("knowledgebase-agent", "../KnowledgeBase.Agent/KnowledgeBase.Agent.csproj")
#pragma warning restore ASPIREDOTNETPROJECT001
    .WithReference(cache)
    .WaitFor(cache)
    .WithEnvironment("Research__SearxngEndpoint", searxng.GetEndpoint("http"))
    .WithEnvironment("Wiki__RootDirectory", rootDirectory)
    .WithEnvironment("Authentication__TenantId", entraTenantId)
    .WithEnvironment("Authentication__ClientId", entraClientId)
    .WithEnvironment("Authentication__ClientSecret", entraClientSecret)
    .WithEnvironment("OpenAICompatible__Endpoint", openAICompatibleEndpoint)
    .WithEnvironment("OpenAICompatible__Model", openAICompatibleModel)
    .WithEnvironment("Research__KeeperModel", keeperModel)
    .WithEnvironment("Research__KeepThreshold", keepThreshold)
    .WithEnvironment("Research__InjectionThreshold", injectionThreshold)
    .WithEnvironment("Research__KeeperCallsPerCycle", keeperCallsPerCycle)
    .WithEnvironment("Anthropic__ApiKey", apiKey)
    .WithEnvironment("Anthropic__Model", anthropicModel);

WithOptionalEnvironment(api, "Authentication__ApplicationIdUri", entraApplicationIdUri);
WithOptionalEnvironment(api, "OpenAICompatible__ApiKey", openAICompatibleApiKey);
WithOptionalEnvironment(api, "Wiki__Backup__Remote", wikiBackupRemote);
WithOptionalEnvironment(api, "Wiki__Backup__KeyDirectory", wikiBackupKeyDirectory);

foreach (string agent in agents)
{
    api
        .WithEnvironment($"{agent}__Provider", builder.AddParameter($"{agent}Provider"))
        .WithEnvironment($"{agent}__EnableThinking", builder.AddParameter($"{agent}EnableThinking"));
    WithOptionalEnvironment(api, $"{agent}__Effort", OptionalParameter($"{agent}Effort"));
}

// The instructions and wiki rules are markdown files in the private configuration submodule. A deployment builds them
// into the image; a local run reads them from the submodule so edits apply when the API restarts. Without access to
// the submodule, the scaffold command copies bare templates in its place.
if (builder.ExecutionContext.IsRunMode)
{
    string repositoryRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
    string configDirectory = Path.Combine(repositoryRoot, "config");
    api
        .WithEnvironment("ConfigDirectory", configDirectory)
        .WithScaffoldConfigCommand(Path.Combine(repositoryRoot, "config.template"), configDirectory);
}

// The API shares the host's network so it reaches a model server listening on the host's loopback (such as
// llama-server) without opening that server or the firewall to containers. Redis and the dashboard are therefore
// addressed through their loopback ports (SearXNG too), and the wiki root directory on the host is mounted into the
// container.
api.PublishAsDockerComposeService((resource, service) =>
{
    service.NetworkMode = "host";
    service.Networks.Clear();
    service.Expose.Clear();
    service.Restart = "unless-stopped";
    service.Volumes.Add(new Volume
    {
        Name = "wiki",
        Type = "bind",
        Source = rootDirectory.AsEnvironmentPlaceholder(resource),
        Target = ContainerWikiRoot,
    });

    service.Environment.Remove("HTTP_PORTS");
    service.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{ApiPort}";
    service.Environment["Wiki__RootDirectory"] = ContainerWikiRoot;
    service.Environment["ConnectionStrings__cache"] =
        $"127.0.0.1:{RedisPort},password={cache.Resource.PasswordParameter!.AsEnvironmentPlaceholder(resource)}";
    service.Environment["OTEL_EXPORTER_OTLP_ENDPOINT"] = $"http://127.0.0.1:{DashboardOtlpPort}";
    service.Environment["Research__SearxngEndpoint"] = $"http://127.0.0.1:{SearxngPort}";

    // The deploy key folder is mounted read-only, so nothing in the container can change the key or the pinned host
    // keys. Compose refuses a bind mount whose folder does not exist, and backup is optional, so the mount is only
    // added when a folder is configured.
    if (wikiBackupKeyDirectory is not null)
    {
        service.Volumes.Add(new Volume
        {
            Name = "wiki-backup-key",
            Type = "bind",
            Source = wikiBackupKeyDirectory.AsEnvironmentPlaceholder(resource),
            Target = ContainerWikiBackupKeyDirectory,
            ReadOnly = true,
        });
        service.Environment["Wiki__Backup__KeyDirectory"] = ContainerWikiBackupKeyDirectory;
    }
});

// A fixed port, so the local sign-in redirect address (http://localhost:5173/signin-oidc) can be registered in Entra.
// Browser logs (a preview API) let the UI's console and network calls be read from the dashboard and by agents.
#pragma warning disable ASPIREBROWSERLOGS001
IResourceBuilder<ViteAppResource> web = builder
    .AddViteApp("knowledgebase-web", "../KnowledgeBase.Web")
    .WithPnpm()
    .WithEndpoint("http", endpoint => endpoint.Port = 5173)
    .WithReference(api)
    .WaitFor(api)
    .WithBrowserLogs();
#pragma warning restore ASPIREBROWSERLOGS001

api.PublishWithContainerFiles(web, "wwwroot");

// The images are built on the machine that runs them (the deployment VM's runner), so they target its architecture
// rather than Aspire's default of linux/amd64, which cannot run on an ARM64 host. The API is experimental.
#pragma warning disable ASPIREPIPELINES003
ContainerTargetPlatform hostPlatform = RuntimeInformation.OSArchitecture == Architecture.Arm64
    ? ContainerTargetPlatform.LinuxArm64
    : ContainerTargetPlatform.LinuxAmd64;
api.WithContainerBuildOptions(context => context.TargetPlatform = hostPlatform);
web.WithContainerBuildOptions(context => context.TargetPlatform = hostPlatform);
searxng.WithContainerBuildOptions(context => context.TargetPlatform = hostPlatform);
#pragma warning restore ASPIREPIPELINES003

builder.Build().Run();

// Aspire treats a parameter with an empty value as missing and fails the deployment, so an optional setting only becomes
// a parameter when it has a value. Without one the app is not told about it and uses its own default.
IResourceBuilder<ParameterResource>? OptionalParameter(string name, bool secret = false) =>
    string.IsNullOrWhiteSpace(builder.Configuration[$"Parameters:{name}"]) ? null : builder.AddParameter(name, secret);

void WithOptionalEnvironment<T>(
    IResourceBuilder<T> resource, string variable, IResourceBuilder<ParameterResource>? parameter)
    where T : IResourceWithEnvironment
{
    if (parameter is not null)
    {
        resource.WithEnvironment(variable, parameter);
    }
}

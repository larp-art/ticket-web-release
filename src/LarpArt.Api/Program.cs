using LarpArt.Api;
using LarpArt.Api.Authorization;
using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using LarpArt.Localization;

var builder = WebApplication.CreateBuilder(args);

// Docker-Compose-Secrets statt Klartext-Passwörter in .env (siehe secrets/README.md): jede
// Datei unter /run/secrets/ wird ein Config-Key, Doppelunterstrich im Dateinamen wird wie bei
// Umgebungsvariablen zu ":" aufgelöst (Jwt__Secret -> Jwt:Secret). Optional, damit die App
// auch ganz ohne gemountete Secrets startet (z.B. lokale Entwicklung mit appsettings.json).
builder.Configuration.AddKeyPerFile(directoryPath: "/run/secrets", optional: true);

var jwtSecret = builder.Configuration["Jwt:Secret"] ?? "";
var knownInsecureSecrets = new HashSet<string>
{
    "CHANGE_ME_TO_A_LONG_RANDOM_SECRET_KEY_AT_LEAST_32_CHARS",
    "development-secret-key-min-32-characters-long",
};
if (string.IsNullOrWhiteSpace(jwtSecret) || knownInsecureSecrets.Contains(jwtSecret) || jwtSecret.Length < 32)
    throw new InvalidOperationException(
        "Jwt:Secret fehlt oder entspricht einem unsicheren Standardwert. " +
        "Setze einen starken Zufallsschlüssel (≥32 Zeichen) in der Umgebungsvariablen JWT_SECRET.");

// ConnectionStrings:DefaultConnection kommt ohne Passwort aus der .env (siehe dortigen
// Kommentar) — das Passwort für den internen Postgres-Container liegt stattdessen in
// secrets/Db__Password. Bei einer extern verwalteten Datenbank kann die .env den Connection-
// String stattdessen weiterhin komplett inkl. Passwort enthalten; dann bleibt Db:Password
// leer und der String wird unverändert übernommen.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection fehlt.");
var dbPassword = builder.Configuration["Db:Password"];
if (!string.IsNullOrEmpty(dbPassword))
    connectionString = new NpgsqlConnectionStringBuilder(connectionString) { Password = dbPassword }.ConnectionString;

// Zurück in die Konfiguration schreiben, nicht nur als lokale Variable halten — Addons (siehe
// Plugin-Loader weiter unten) bekommen nur die rohe IConfiguration übergeben, nie diese lokale
// Variable. Ohne das hier verbindet sich jede eigene DbContext eines Addons (z.B. Shop) mit dem
// passwortlosen Connection-String direkt aus der .env und scheitert an SASL/SCRAM.
builder.Configuration["ConnectionStrings:DefaultConnection"] = connectionString;

// Telemetrie (LarpArt.Api.Telemetry): zählt Fachvorgänge beim Speichern, stündliches Paket an larp-art.eu
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LarpArt.Api.Telemetry.TelemetryRecorder>();
builder.Services.AddSingleton<LarpArt.Api.Telemetry.TelemetrySaveChangesInterceptor>();
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql(connectionString)
           .AddInterceptors(sp.GetRequiredService<LarpArt.Api.Telemetry.TelemetrySaveChangesInterceptor>())
           .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));

builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
    {
        // Länge statt erzwungener Zeichenklassen (Groß-/Kleinschreibung, Symbole) — laut
        // NIST 800-63B trägt Länge deutlich mehr zur tatsächlichen Passwortstärke bei als
        // Komplexitätsregeln, die bei Hobby-Projekt-Nutzer:innen oft nur zu vorhersehbaren
        // Mustern (z.B. "Passwort1!") statt echter Entropie führen.
        options.Password.RequiredLength = 10;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddErrorDescriber<LarpArt.Api.Services.LocalizedIdentityErrors>()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Secret"]!))
        };
        // JWTs sind 7 Tage gültig und tragen Rollen als Claims — ohne diese Prüfung würde ein
        // per Admin entzogener/kompromittierter Account (oder ein per Passwortänderung
        // "ausgeloggter" Account) mit seinem bereits ausgestellten Token bis zum Ablauf weiter
        // funktionieren. SecurityStamp wird von Identity bei Rollenänderung (siehe
        // AdminController) sowie automatisch bei Passwort-Änderung/-Reset rotiert; ein
        // Mismatch bedeutet also "dieses Token wurde seither widerrufen" (TokenRevocation).
        options.Events = new JwtBearerEvents
        {
            // Generisch für jeden Endpunkt, der per <iframe src="..."> eingebunden wird (z.B.
            // ein Addon-Widget, siehe LarpArt.PluginContracts.IPluginModule.AdminWidgetPath) —
            // ein simpler Browser-Iframe kann keinen Authorization-Header mitschicken, JWTs
            // liegen hier aber nur im localStorage, nicht als Cookie. Analog zum etablierten
            // SignalR-Muster (?access_token=) wird der Token daher zusätzlich aus der Query
            // akzeptiert. Betrifft nur eingehende Requests, ändert nichts am normalen
            // Bearer-Header-Fluss.
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken))
                    context.Token = accessToken;
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                await TokenRevocation.CheckAsync(context);

                // Check-In-Token der App (CheckInSecurity) gilt nur für die Schnittstelle der Check-In-App, nicht für die übrige Webseite
                if (context.Principal?.FindFirstValue(LarpArt.Api.Services.CheckInSecurity.DeviceClaim) != null
                    && !context.HttpContext.Request.Path.StartsWithSegments(LarpArt.Api.Services.CheckInSecurity.PathPrefix))
                    context.Fail(L.T("auth.token.checkInOnly"));
            },
        };
    });

// SmtpEmailService zusätzlich direkt auflösbar — SettingsController braucht TestAsync für den Verbindungstest.
builder.Services.AddScoped<SmtpEmailService>();
builder.Services.AddScoped<IEmailService>(sp => sp.GetRequiredService<SmtpEmailService>());
builder.Services.AddScoped<IEmailTemplateService, EmailTemplateService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<IEmailOutboxService, EmailOutboxService>();
builder.Services.AddScoped<LarpArt.Api.Services.OrgaFinanceService>();
builder.Services.AddScoped<LarpArt.Api.Services.RegistrationMailer>();
builder.Services.AddScoped<LarpArt.Api.Services.SiteIdentity>();
builder.Services.AddScoped<LarpArt.Api.Services.InvoiceService>();
builder.Services.AddScoped<LarpArt.Api.Services.CheckInSyncService>();
builder.Services.AddScoped<IEmailConfigService, EmailConfigService>();
builder.Services.AddScoped<IFeatureFlagService, FeatureFlagService>();
builder.Services.AddScoped<IPaymentRecipientService, PaymentRecipientService>();
builder.Services.AddSingleton<ShopPaymentConfig>();
// Online-Zahlung über Stripe (Einstellungen → Online-Zahlung, docs/stripe.md): direkte HTTPS-Aufrufe ohne SDK; der Zugang
// steht in den Einstellungen und gilt ohne Neustart (StripeConfig), auch für Addons
builder.Services.AddHttpClient(StripeClient.HttpClientName, client =>
{
    client.Timeout = StripeClient.Timeout;
    client.MaxResponseContentBufferSize = 1_000_000;
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<StripeClient>();
builder.Services.AddSingleton<StripeConfig>();
builder.Services.AddHostedService<StripeLicenseWatcher>();
builder.Services.AddScoped<RegistrationPayments>();
builder.Services.AddScoped<StripePayments>();
builder.Services.AddScoped<IExportService, ExportService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IAuthorizationHandler, ModulePermissionHandler>();
// Eventmanager: eingeschränkte Rollen und Freigabelisten je Veranstaltung (siehe EventAccessAttribute)
builder.Services.AddScoped<IAuthorizationHandler, EventAccessHandler>();
// Dieselbe Prüfung für Addons, ohne dass sie Typen des Kerns kennen müssen (siehe PluginEventAccess)
builder.Services.AddPluginEventAccess();
// Detailpläne (Addon Zeltplaner) über dem Grundriss, Grundplan und Gruppenplaner für Addons (siehe PluginDetailPlans)
builder.Services.AddPluginDetailPlans();
builder.Services.AddScoped<Microsoft.AspNetCore.Authentication.IClaimsTransformation, RestrictedRolesTransformation>();

// Rollen-Matrix-gestützte Berechtigungen (Einstellungen -> Rollen) — Admin und die in
// FallbackRoles genannten eingebauten Rollen dürfen wie bisher unbedingt, zusätzlich jede
// Rolle mit gesetztem Haken für das jeweilige Modul (siehe ModulePermissionHandler).
// Delete-Aktionen bleiben bewusst separat per [Authorize(Roles = "Admin")] gesichert, nicht
// Teil dieser Policies.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("EditEvents", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Events, ["Editor"])));
    // Veranstaltungen anlegen und duplizieren: wie EditEvents, dazu das Recht "Veranstaltungen anlegen" eingeschränkter Rollen
    options.AddPolicy("CreateEvents", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.CreateEvents, ["Editor"])));
    // Inhalte der Website (Mediathek, Downloads): hat nichts mit einzelnen Veranstaltungen zu tun, gilt also auch für eine
    // eingeschränkte Rolle Editor
    options.AddPolicy("SiteEditor", p => p.RequireAssertion(c => RoleClaims.HasAny(c.User, "Admin", "Editor")));
    options.AddPolicy("EditPaymentRecipients", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.PaymentRecipients, [])));
    options.AddPolicy("EditPages", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Pages, ["Editor"])));
    // Orga-Bereich: bewusst ohne Fallback-Rollen — nur Admin und per Rollen-Matrix freigegebene Rollen.
    options.AddPolicy("Orga", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Orga, [])));
    // Orga-Finanzen: eigenes Recht, unabhängig vom Orga-Zugang (Finanzdaten sind sensibel).
    options.AddPolicy("OrgaFinance", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.OrgaFinance, [])));
    // Check-In-App (API v2): ohne Fallback-Rollen — die eingebauten Rollen CheckIn/Registrar/Ticketverwaltung
    // bekommen die Haken per Migration vorbelegt und lassen sich so in der Rollen-Matrix auch wieder entziehen.
    options.AddPolicy("CheckInApp", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.CheckInApp, [])));
    options.AddPolicy("CheckInConflicts", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.CheckInConflicts, [])));
    // Infomails: ohne Fallback-Rollen — Admin und per Rollen-Matrix freigegebene Rollen (z.B. ein Plot-Team)
    options.AddPolicy("Infomails", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Infomails, [])));
    // Dashboard sehen (z. B. die Anordnung der Kacheln lesen): Admin und Rollen mit dem Haken in der Rollen-Matrix
    options.AddPolicy("Dashboard", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Dashboard, [])));
    options.AddPolicy("EditLocations", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Locations, ["Editor", "EventManager"])));
    options.AddPolicy("ManageDistribution", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Distribution, ["Editor", "Registrar", "EventManager"])));
    // Lagergruppen und zugeteilte Gruppen: wie die Spielerverteilung, dazu die Ticketverwaltung (dort öffnet sich dasselbe Fenster)
    options.AddPolicy("ManageCampGroups", p => p.Requirements.Add(new ModulePermissionRequirement(ModulePermission.Distribution, ["Editor", "Registrar", "EventManager", "Ticketverwaltung"])));
});
builder.Services.AddMemoryCache();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddScoped<TwoFactorService>();
builder.Services.AddScoped<AuthTokenService>();
builder.Services.AddScoped<AccountDeletionService>();
// Konten-Abfrage für Addons (plugin-contracts 1.3.0, siehe Services/AccountServices.cs)
builder.Services.AddScoped<LarpArt.PluginContracts.Accounts.IHostUserDirectory, HostUserDirectory>();
// Bildspeicher der Galerien: Zugang aus Einstellungen → R2-Buckets über der Server-Konfiguration, gilt ohne Neustart
// (ObjectStorageConfig, docs/bildspeicher.md)
builder.Services.AddSingleton(sp => new ObjectStorageAccess(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<ObjectStorageConfig>();
builder.Services.AddSingleton<IR2StorageService>(sp => new S3ObjectStorageService(sp.GetRequiredService<ObjectStorageAccess>()));
builder.Services.AddSingleton<LarpArt.Api.Services.GalleryAccess>();

builder.Services.AddHttpClient();
builder.Services.AddScoped<What3WordsClient>();
builder.Services.AddHttpClient(OutboundUrl.ClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = OutboundUrl.MaxResponseBytes;
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    ConnectCallback = OutboundUrl.ConnectAsync,
});
// Location-Hubs (z.B. larp-locations.eu): nur öffentliche https-Ziele; LocationHubs:AllowPrivateNetworks
// nur für Tests mit einem Hub im lokalen Netz.
var allowPrivateHubs = builder.Configuration.GetValue("LocationHubs:AllowPrivateNetworks", false);
builder.Services.AddHttpClient(LocationHubSync.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
    client.MaxResponseContentBufferSize = OutboundUrl.MaxResponseBytes;
}).ConfigurePrimaryHttpMessageHandler(() => allowPrivateHubs
    ? new SocketsHttpHandler { AllowAutoRedirect = false }
    : new SocketsHttpHandler { AllowAutoRedirect = false, ConnectCallback = OutboundUrl.ConnectAsync });
builder.Services.AddSingleton<LocationHubSignal>();
builder.Services.AddScoped<LocationHubSync>();
builder.Services.AddScoped<LocationHubPull>();
builder.Services.AddHostedService<LocationHubWorker>();
// Partner-Kalender (z.B. Hexer-Charta): Events mit Haken melden; nur öffentliche https-Ziele, PartnerCalendars:AllowPrivateNetworks
// nur für Tests mit einem Partner im lokalen Netz
var allowPrivatePartners = builder.Configuration.GetValue("PartnerCalendars:AllowPrivateNetworks", false);
builder.Services.AddHttpClient(PartnerCalendarSync.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = OutboundUrl.MaxResponseBytes;
}).ConfigurePrimaryHttpMessageHandler(() => allowPrivatePartners
    ? new SocketsHttpHandler { AllowAutoRedirect = false }
    : new SocketsHttpHandler { AllowAutoRedirect = false, ConnectCallback = OutboundUrl.ConnectAsync });
builder.Services.AddSingleton<PartnerCalendarSignal>();
builder.Services.AddScoped<PartnerCalendarSync>();
builder.Services.AddHostedService<PartnerCalendarWorker>();
// Erinnerungen vor dem Ende einer Preisstufe (stündlicher Lauf, abschaltbar mit PaymentStageReminders:Worker=false)
builder.Services.AddScoped<PaymentStageReminders>();
builder.Services.AddHostedService<PaymentStageReminderWorker>();
var mvcBuilder = builder.Services.AddControllers().AddJsonOptions(opts =>
    opts.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
// Zu große Uploads mit Größe und Grenze melden, alles andere wie gewohnt
mvcBuilder.ConfigureApiBehaviorOptions(opts =>
{
    var standard = opts.InvalidModelStateResponseFactory;
    opts.InvalidModelStateResponseFactory = context => UploadTooLarge.Response(context.HttpContext) ?? standard(context);
});
builder.Services.AddOpenApi();

// Addons (Shop, Infomail-Designer, ...) sind nicht Teil dieses Repos: separat gebaute
// DLLs, die zur Laufzeit aus plugins/ geladen werden — siehe LarpArt.Api.Plugins.PluginLoader
// und LarpArt.PluginContracts.IPluginModule für den vollständigen Mechanismus.
var pluginsPath = builder.Configuration["Plugins:Path"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "plugins");
var pluginLoaderLogger = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<PluginLoader>();

// Lizenz (LarpArt.PluginContracts.Licensing, wie larp-art-base): Schlüssel als Docker-Secret secrets/Licensing__Key
// (per AddKeyPerFile oben schon Licensing:Key), Domain aus der Website-Adresse. Gesperrt wird nie — ohne gültige Lizenz zeigt
// jede öffentliche Seite einen Hinweis, das Admin-Dashboard eine Kachel (LicensingController). Ein kurzer Check hier vor dem
// Laden der Addons bestimmt, welche Addons geladen werden; ist der Lizenzserver nicht erreichbar, werden alle geladen (null).
// Domain: ausdrücklich Licensing:Domain, sonst SITE_URL (Email:SiteUrl, setzen alle Compose-Dateien), erst zuletzt AllowedOrigins:0 —
// das Testsystem setzt AllowedOrigins__0 nicht, dort wäre der erste Eintrag aus appsettings.json "localhost".
var licensingDomain = LarpArt.PluginContracts.Licensing.LicenseTrust.NormalizeDomain(
    new[] { builder.Configuration["Licensing:Domain"], builder.Configuration["Email:SiteUrl"], builder.Configuration["AllowedOrigins:0"] }
        .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)));
builder.Configuration["Licensing:Domain"] = licensingDomain;
// Schlüssel: im Admin-Bereich eingetragen (SiteSettings.LicenseKey) vor secrets/Licensing__Key. Bereinigt (Zeilenumbruch am Ende
// der Secret-Datei), damit Boot-Check und LicenseGuard denselben Wert lesen.
var secretLicensingKey = LicenseKeySettings.Clean(builder.Configuration["Licensing:Key"]);
var settingsLicensingKey = await LicenseKeySettings.LoadFromDatabaseAsync(connectionString, pluginLoaderLogger);
builder.Configuration["Licensing:Key"] = settingsLicensingKey ?? secretLicensingKey;
builder.Services.AddSingleton(new LicenseKeySettings(secretLicensingKey, settingsLicensingKey ?? secretLicensingKey));
builder.Services.AddSingleton<LarpArt.PluginContracts.Licensing.ILicenseSnapshotStore, SiteSettingsLicenseSnapshotStore>();
LarpArt.PluginContracts.Licensing.ServiceCollectionExtensions.AddLicenseGuard(builder.Services);
IReadOnlySet<string>? entitledAddonKeysAtBoot = null;
var licensingKey = builder.Configuration["Licensing:Key"];
if (!string.IsNullOrWhiteSpace(licensingKey))
{
    using var bootCheckClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    var bootOutcome = await LarpArt.PluginContracts.Licensing.LicenseCheckClient.CheckAsync(bootCheckClient,
        LarpArt.PluginContracts.Licensing.LicenseTrust.BaseUrls(builder.Configuration), licensingKey.Trim(), licensingDomain, CancellationToken.None);
    if (bootOutcome.Success)
        entitledAddonKeysAtBoot = bootOutcome.Valid ? bootOutcome.EntitledAddonKeys : new HashSet<string>();
}

// Automatische Addon-Installation (Plugins/AddonUpdates.cs): wartende Pakete aus plugins/.bereit nach einer Datenbank-Sicherung
// einsetzen, bevor geladen wird. Geholt wird im Hintergrund (AddonUpdateWorker), neu gestartet nachts oder per Knopf.
var addonUpdateOptions = AddonUpdateOptions.From(builder.Configuration, pluginsPath);
var addonVerifier = AddonUpdateOptions.CreateVerifier(builder.Configuration, builder.Environment);
await AddonStartup.ApplyStagedAsync(addonUpdateOptions, connectionString, addonVerifier, pluginLoaderLogger);
builder.Services.AddSingleton(addonUpdateOptions);
builder.Services.AddSingleton(addonVerifier);
builder.Services.AddHttpClient(AddonUpdateService.HttpClientName);
builder.Services.AddSingleton<AddonUpdateService>();
builder.Services.AddSingleton<SystemRestarter>();
builder.Services.AddHostedService<AddonUpdateWorker>();

var plugins = new PluginLoader(pluginsPath, pluginLoaderLogger, addonUpdateOptions.RequireSignature ? addonVerifier : null)
    .LoadPlugins(entitledAddonKeysAtBoot);

foreach (var plugin in plugins)
{
    plugin.Module.ConfigureServices(builder.Services, builder.Configuration);
    mvcBuilder.PartManager.ApplicationParts.Add(new AssemblyPart(plugin.Assembly));
}

// Injizierbar für PluginsController (GET /api/admin/plugins) — damit kann das Frontend generisch
// anzeigen, welche Addons aktuell geladen sind, ohne dass der Kern einzelne Addons kennen muss.
builder.Services.AddSingleton<IReadOnlyList<LoadedPlugin>>(plugins);
// Stand beim Start für „Neustart nötig“, wenn sich die Freischaltung eines Addons ändert (Plugins/AddonActivation.cs)
builder.Services.AddSingleton(AddonBootState.Create(entitledAddonKeysAtBoot, plugins.Select(p => p.Module.Key)));

builder.Services.AddHttpClient(LarpArt.Api.Telemetry.TelemetryService.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<LarpArt.Api.Telemetry.TelemetryService>();
builder.Services.AddHostedService<LarpArt.Api.Telemetry.TelemetryWorker>();

builder.Services.AddRateLimiter(options =>
{
    // Pro Client-IP partitioniert (nicht global geteilt) — sonst teilen sich alle Besucher
    // denselben Topf und ein einzelnes Skript (oder ein vielbeschäftigter Tester) kann jeden
    // anderen versehentlich aussperren.
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(15),
                PermitLimit = 10,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    options.AddPolicy("registration", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(5),
                PermitLimit = 5,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    // Bewerbungen einreichen, ändern, zurückziehen: geht nur mit E-Mail und Code einer Buchung. Großzügiger als
    // "registration", weil eine Person mehrere Bewerbungen hat (Event.MaxApplicationsPerRegistration, bis 20).
    options.AddPolicy("application", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(10),
                PermitLimit = 20,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    // Ebenfalls pro IP partitioniert — dieser Endpunkt ist ein reiner GET ohne Formular-
    // Reibung und würde sonst eine Gästeliste enumerierbar machen.
    // Passwort einer Galerie: gegen Durchprobieren pro IP, eigener Topf (nicht der der Anmeldung)
    options.AddPolicy("gallery-unlock", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(15),
                PermitLimit = 10,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    options.AddPolicy("invitation-check", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 10,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    // Rabattcode prüfen (EventsController.CheckDiscountCode): pro IP, damit sich Codes nicht durchprobieren lassen
    options.AddPolicy("discount-code", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(10),
                PermitLimit = 10,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    // Mails von "Meine Buchung" anfordern (Zahlungsdaten neu anfordern): eigener Topf pro IP, damit es nicht den Login
    // ("auth") mit aufbraucht; je Buchung begrenzt zusätzlich der Controller (eine Mail in 10 Minuten)
    options.AddPolicy("booking-mail", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(15),
                PermitLimit = 5,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    // Online-Zahlung von "Meine Buchung" (Bezahlseite öffnen, Rückkehr bestätigen): jeder Aufruf fragt bei Stripe an
    options.AddPolicy("booking-payment", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(10),
                PermitLimit = 20,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            }));
    options.RejectionStatusCode = 429;
});

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? [])
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials()));

var app = builder.Build();

// Deployment läuft hinter zwei Reverse-Proxy-Hops (interner nginx-Container im eigenen
// Docker-Compose-Stack, davor optional ein externer Host-/Zentral-Proxy) — ohne das hier
// würde HttpContext.Connection.RemoteIpAddress immer nur die IP des internen
// nginx-Containers liefern, wodurch sich wieder alle echten Besucher einen Topf beim
// Rate-Limiting teilen.
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    // Der interne nginx ermittelt die Client-IP selbst (real_ip, TRUSTED_PROXIES) und gibt nur noch diese eine Adresse
    // weiter. Die API nimmt deshalb genau einen Eintrag und nur von Adressen aus privaten Netzen (Docker-Netz des nginx).
    // Eine vom Client mitgeschickte X-Forwarded-For-Kette kann so keine fremde IP mehr vorgeben.
    ForwardLimit = 1,
};
forwardedHeadersOptions.KnownIPNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
foreach (var network in new[] { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "::1/128", "fc00::/7" })
    forwardedHeadersOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
app.UseForwardedHeaders(forwardedHeadersOptions);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Serve uploaded files as static content
var uploadsPath = builder.Configuration["UploadsPath"]
    ?? Path.Combine(app.Environment.ContentRootPath, "uploads");
Directory.CreateDirectory(uploadsPath);
// Interne Orga-Ablage (uploads/_orga): nie als statische Datei — nur über die angemeldete API (OrgaController,
// OrgaFinanceController, OrgaRolesController). Dokumente von Locations ebenso (nur LocationsController, als Download),
// Dateien der Download-Mediathek auch (nur DownloadsController, damit nicht veröffentlichte verborgen bleiben).
// Gilt auch ohne vorgeschalteten nginx.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/uploads/_orga", StringComparison.OrdinalIgnoreCase)
        || ctx.Request.Path.StartsWithSegments("/uploads/locations", StringComparison.OrdinalIgnoreCase)
        || ctx.Request.Path.StartsWithSegments("/uploads/_downloads", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads",
});

app.UseCors();
// Sprache der Anfrage (L.T), vor allem, was selbst Meldungen schreibt
app.UseMiddleware<RequestLanguageMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UsePasswordChangeEnforcement();
app.UseTwoFactorSetupEnforcement();
app.UseRateLimiter();
app.UseMiddleware<LarpArt.Api.Telemetry.TelemetryAddonUsageMiddleware>();
app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    // Datenbanken aus Larp-Art-Tickets bis v2.1 einmalig auf die gemeinsame Migrationskette umstellen
    await LarpArt.Infrastructure.Data.TicketsBridge.TicketsMigrationBridge.RunAsync(db, app.Logger);
    await db.Database.MigrateAsync();
    // Lizenz: War der eingetragene Schlüssel beim Start nicht lesbar (Datenbank kam erst später), jetzt nachholen, bevor die
    // Lizenzprüfung im Hintergrund startet — sonst liefe die Instanz bis zum nächsten Neustart als „nicht lizenziert“.
    if (LicenseKeySettings.KeyMissedAtStart(settingsLicensingKey,
            await db.SiteSettings.AsNoTracking().Where(s => s.LicenseKey != null).Select(s => s.LicenseKey).FirstOrDefaultAsync()) is { } lateKey)
    {
        app.Configuration["Licensing:Key"] = lateKey;
        app.Logger.LogWarning("Eingetragener Lizenzschlüssel erst nach dem Start lesbar, gilt ab jetzt. Addons folgen der Lizenz nach dem nächsten Neustart.");
    }
    // Abschaltbare Bereiche: bestehende Veranstaltungen einmalig aus ihren Daten ableiten (siehe EventModuleDefaults)
    var derivedEvents = await EventModuleDefaults.BackfillAsync(db);
    if (derivedEvents > 0) app.Logger.LogInformation("Abschaltbare Bereiche für {Count} Veranstaltungen aus ihren Daten abgeleitet.", derivedEvents);
    // Gruppenliste: von der Migration aus den Tickets übernommene Namen abschließen (siehe PlayerGroupList)
    var importedGroups = await PlayerGroupList.CompleteImportAsync(db);
    if (importedGroups > 0) app.Logger.LogInformation("{Count} Gruppen aus den Tickets in die Gruppenliste übernommen.", importedGroups);
    // Frühere englische Eingabefelder in die Inhaltsübersetzungen übernehmen (siehe EnglishFieldsImport)
    var english = await EnglishFieldsImport.RunAsync(db);
    if (english.Moved > 0 || english.Kept > 0)
        app.Logger.LogInformation("Englische Felder: {Moved} Texte in die Inhaltsübersetzungen übernommen, {Kept} stehen gelassen.", english.Moved, english.Kept);
    // Sprachen, angepasste Texte und Inhaltsübersetzungen in den Speicher (siehe TextStore)
    await TextStore.ReloadAsync(db);
    await SeedRolesAsync(scope.ServiceProvider);
    await AdminSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(), builder.Configuration, app.Logger);

    // Im Admin-UI gesetzte SMTP-Zugangsdaten (SiteSettings) zurück in die Konfiguration
    // schreiben — genau wie beim Db:Password-Fix oben, nur hier zwangsläufig erst hier (nach
    // app.Build()), weil das Passwort per ASP.NET Data Protection verschlüsselt ist und daher
    // Datenbank + IDataProtectionProvider aus der DI braucht, beides vor builder.Build() noch
    // nicht verfügbar. Betrifft Addons mit eigenem SMTP-Versand (z.B. Shop.Plugin.ShopMailer),
    // die wie der Kern selbst die rohe IConfiguration lesen (siehe deren eigene Kommentare) —
    // ohne das hier sehen sie nur die .env-Werte, nie das im Admin-UI gesetzte Passwort.
    // Anders als beim Kern (SmtpEmailService liest bei jedem Versand frisch aus der DB, eine
    // Änderung wirkt dort sofort) ist das hier nur ein einmaliger Snapshot beim Start — ein
    // im Admin-UI geändertes Passwort erreicht Addons daher erst nach einem Neustart.
    var siteSettings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync();
    if (siteSettings != null)
    {
        if (!string.IsNullOrEmpty(siteSettings.EmailHost))
            builder.Configuration["Email:Host"] = siteSettings.EmailHost;
        if (siteSettings.EmailPort != null)
            builder.Configuration["Email:Port"] = siteSettings.EmailPort.Value.ToString();
        if (!string.IsNullOrEmpty(siteSettings.EmailUsername))
            builder.Configuration["Email:Username"] = siteSettings.EmailUsername;
        if (!string.IsNullOrEmpty(siteSettings.EmailFrom))
            builder.Configuration["Email:From"] = siteSettings.EmailFrom;
        if (!string.IsNullOrEmpty(siteSettings.EmailPasswordEncrypted))
        {
            try
            {
                var dataProtection = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>();
                builder.Configuration["Email:Password"] = dataProtection
                    .CreateProtector(SiteSettings.EmailPasswordProtectorPurpose)
                    .Unprotect(siteSettings.EmailPasswordEncrypted);
            }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Konnte im Admin-UI gesetztes SMTP-Passwort nicht entschlüsseln — Addons nutzen ggf. das .env-Passwort.");
            }
        }
    }

    // Standard-Zahlungsempfänger für Addons mit eigenem Bestellprozess (z.B. Shop); anders als die SMTP-Zugangsdaten oben
    // gelten spätere Änderungen sofort (PaymentRecipientsController)
    await app.Services.GetRequiredService<ShopPaymentConfig>().ApplyAsync(db);
    // Stripe-Zugang aus den Einstellungen in den Speicher und (für Addons) in die Konfiguration; Änderungen gelten sofort
    // (StripeSettingsController)
    await app.Services.GetRequiredService<StripeConfig>().ApplyAsync(db);
    // Bildspeicher der Galerien aus den Einstellungen (StorageSettingsController); Änderungen gelten sofort
    await app.Services.GetRequiredService<ObjectStorageConfig>().ApplyAsync(db);

    foreach (var plugin in plugins)
        await plugin.Module.MigrateAsync(scope.ServiceProvider);
}

app.Run();

static async Task SeedRolesAsync(IServiceProvider services)
{
    var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    string[] roles = ["Admin", "Editor", "Registrar", "Observer", "EventManager", "Kassenwart", "CheckIn", "CheckInKeyUser", "Ticketverwaltung"];

    foreach (var role in roles)
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new IdentityRole<Guid>(role));
    }

    // Vorbelegung der Check-In-Rechte für die eingebauten Rollen — nur wenn es noch keine RoleConfig gibt,
    // damit spätere Änderungen in der Rollen-Matrix nicht überschrieben werden.
    var db = services.GetRequiredService<AppDbContext>();
    string[] checkInRoles = ["CheckIn", "CheckInKeyUser", "Registrar", "Ticketverwaltung"];
    var existing = await db.RoleConfigs.Where(r => checkInRoles.Contains(r.RoleName)).Select(r => r.RoleName).ToListAsync();
    foreach (var role in checkInRoles.Except(existing))
    {
        db.RoleConfigs.Add(new RoleConfig
        {
            RoleName = role,
            CanUseCheckInApp = true,
            CanCheckInAll = true,
            CanResolveCheckInConflicts = role != "CheckIn",
            CanManageCheckInDevice = role == "CheckInKeyUser",
            CanSeeDashboard = role is not ("CheckIn" or "CheckInKeyUser"),
        });
    }
    // Zugangscode sehen: vorbelegt für EventManager (in der Rollen-Matrix änderbar)
    if (!await db.RoleConfigs.AnyAsync(r => r.RoleName == "EventManager"))
        db.RoleConfigs.Add(new RoleConfig { RoleName = "EventManager", CanSeeAccessCode = true, CanSeeDashboard = true });
    // Dashboard sehen: vorbelegt für die übrigen eingebauten Admin-Rollen (fehlende Zeilen anlegen)
    await db.SaveChangesAsync();
    string[] dashboardRoles = ["Editor", "Observer", "Kassenwart"];
    var withConfig = await db.RoleConfigs.Where(r => dashboardRoles.Contains(r.RoleName)).Select(r => r.RoleName).ToListAsync();
    foreach (var role in dashboardRoles.Except(withConfig))
        db.RoleConfigs.Add(new RoleConfig { RoleName = role, CanSeeDashboard = true });
    await db.SaveChangesAsync();
}


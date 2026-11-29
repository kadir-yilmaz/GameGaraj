using GameGaraj.WebUI.Extensions;
using GameGaraj.WebUI.Services.Abstract;
using GameGaraj.WebUI.Services.Concrete;
using GameGaraj.WebUI.Settings;
using GameGaraj.Shared.Observability;
using GameGaraj.Shared.Chaos;
using MassTransit;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using System.Security.Claims;
using System.Text.Json;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication;
using AspNetCoreHero.ToastNotification;
using AspNetCoreHero.ToastNotification.Extensions;
using Microsoft.AspNetCore.DataProtection;
using StackExchange.Redis;
using Microsoft.AspNetCore.HttpOverrides;

var cultureInfo = new System.Globalization.CultureInfo("tr-TR");
cultureInfo.NumberFormat.NumberDecimalSeparator = ".";
cultureInfo.NumberFormat.NumberGroupSeparator = ",";
cultureInfo.NumberFormat.CurrencyDecimalSeparator = ".";
cultureInfo.NumberFormat.CurrencyGroupSeparator = ",";
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = cultureInfo;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = cultureInfo;

var builder = WebApplication.CreateBuilder(args);

// Tracing (sadece siparis akisi -> Jaeger)
builder.AddOrderTracing("GameGaraj.WebUI");
builder.AddPrometheusMetrics("webui");

// Elasticsearch Logging (tek sabit index: gamegaraj-webui-logs)
builder.AddSimpleElasticLogging("webui");

// Options Pattern - appsettings.json'dan ayarlarÄ± okuma
builder.Services.Configure<ServiceApiSettings>(builder.Configuration.GetSection("ServiceApiSettings"));
builder.Services.Configure<ObservabilitySettings>(builder.Configuration.GetSection("ObservabilitySettings"));
builder.Services.Configure<DbCenterSettings>(builder.Configuration.GetSection("DbCenter"));
builder.Services.AddSingleton<GameGaraj.WebUI.Services.Concrete.DbCenterService>();

// HttpContextAccessor
builder.Services.AddHttpContextAccessor();

// Services
// builder.Services.AddScoped<IIdentityService, IdentityService>(); // Moved to ServiceExtension

// HttpClient Services
builder.Services.AddHttpClientServices(builder.Configuration);

var serviceApiSettings = builder.Configuration.GetSection("ServiceApiSettings").Get<ServiceApiSettings>() ?? new ServiceApiSettings();

// Data Protection via Redis
var redisUrl = builder.Configuration.GetConnectionString("Redis") ?? builder.Configuration["RedisUrl"];
var dataProtectionBuilder = builder.Services.AddDataProtection()
    .SetApplicationName("GameGarajWebUI");

if (!string.IsNullOrWhiteSpace(redisUrl) &&
    !redisUrl.Contains("abortConnect=false", StringComparison.OrdinalIgnoreCase))
{
    redisUrl = redisUrl.Contains('?') ? $"{redisUrl}&abortConnect=false" : $"{redisUrl},abortConnect=false";
}

  try
  {
      if (string.IsNullOrWhiteSpace(redisUrl))
      {
          throw new InvalidOperationException("Redis connection is not configured.");
      }

      var redisOptions = ConfigurationOptions.Parse(redisUrl);
      redisOptions.AbortOnConnectFail = true; // Redis kapalıysa hemen catch'e düşüp FileSystem + MemoryCache fallback kullansın
      redisOptions.ConnectTimeout = 1500;
      redisOptions.SyncTimeout = 1500;
      redisOptions.AsyncTimeout = 1500;
      var redis = ConnectionMultiplexer.Connect(redisOptions);
      
      dataProtectionBuilder.PersistKeysToStackExchangeRedis(redis, "data-protection:keys");
      builder.Services.AddStackExchangeRedisCache(options =>
      {
          options.ConfigurationOptions = redisOptions;
          options.InstanceName = "GameGarajWebUI:";
      });
  }
  catch (Exception ex)
  {
      var keyPath = builder.Configuration["DataProtection:KeysPath"]
          ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys");
      Directory.CreateDirectory(keyPath);

      Console.WriteLine($"[WARNING] Redis for DataProtection failed: {ex.Message}. Falling back to local keys at {keyPath}.");
      dataProtectionBuilder.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
      builder.Services.AddDistributedMemoryCache();
  }

// Authentication
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
    {
        options.LoginPath = "/Auth/SignIn";
        options.AccessDeniedPath = "/Auth/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Cookie.Name = "GameGarajWebCookie";
        
        // GÃ¼venlik (Security) AyarlarÄ±: XSS ve CSRF korumasÄ±
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always; // HTTPS zorunlu
        options.Cookie.SameSite = SameSiteMode.Lax; // CSRF korumasÄ±

        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                if (context.Principal?.Identity?.IsAuthenticated != true)
                {
                    return;
                }

                // Get the token expiration time from the ticket
                var expiresAtToken = context.Properties.GetTokens().FirstOrDefault(t => t.Name == "expires_at")?.Value;
                if (string.IsNullOrEmpty(expiresAtToken))
                {
                    return;
                }

                if (DateTime.TryParse(expiresAtToken, null, System.Globalization.DateTimeStyles.RoundtripKind, out var expiresAt))
                {
                    // Check if token has expired or is about to expire in less than 60 seconds
                    if (expiresAt.ToUniversalTime() - DateTime.UtcNow < TimeSpan.FromSeconds(60))
                    {
                        var refreshToken = context.Properties.GetTokens().FirstOrDefault(t => t.Name == "refresh_token")?.Value;
                        var identityService = context.HttpContext.RequestServices.GetRequiredService<IIdentityService>();
                        var tokenResponse = await identityService.GetAccessTokenByRefreshTokenAsync(refreshToken);

                        if (tokenResponse != null)
                        {
                            // Update tokens inside ticket properties
                            var tokens = context.Properties.GetTokens().ToList();
                            
                            var accessTokenToken = tokens.FirstOrDefault(t => t.Name == "access_token");
                            if (accessTokenToken != null) accessTokenToken.Value = tokenResponse.AccessToken;
                            
                            var refreshTokenToken = tokens.FirstOrDefault(t => t.Name == "refresh_token");
                            if (refreshTokenToken != null) refreshTokenToken.Value = tokenResponse.RefreshToken;
                            
                            var newExpiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                            var expiresAtItem = tokens.FirstOrDefault(t => t.Name == "expires_at");
                            if (expiresAtItem != null) expiresAtItem.Value = newExpiresAt;

                            context.Properties.StoreTokens(tokens);
                            context.ShouldRenew = true;
                        }
                        else
                        {
                            // Refresh failed, reject the principal (forces logout)
                            context.RejectPrincipal();
                            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        }
                    }
                }
            }
        };
    })
    .AddOpenIdConnect("Keycloak", options =>
    {
        options.Authority = serviceApiSettings.IdentityBaseUri;
        options.ClientId = "web-ui";
        options.ResponseType = "code";
        options.RequireHttpsMetadata = false;
        options.SaveTokens = true;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.CallbackPath = "/signin-oidc";
        options.GetClaimsFromUserInfoEndpoint = true;

        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");
        options.Scope.Add("roles");

        options.TokenValidationParameters.NameClaimType = "preferred_username";
        options.TokenValidationParameters.RoleClaimType = ClaimTypes.Role;

        options.Events = new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = context =>
            {
                if (context.Properties.Items.TryGetValue("kc_idp_hint", out var idpHint) &&
                    !string.IsNullOrWhiteSpace(idpHint))
                {
                    context.ProtocolMessage.SetParameter("kc_idp_hint", idpHint);
                }

                if (context.Properties.Items.TryGetValue("prompt", out var prompt) &&
                    !string.IsNullOrWhiteSpace(prompt))
                {
                    context.ProtocolMessage.Prompt = prompt;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                if (context.Principal?.Identity is not ClaimsIdentity identity)
                {
                    return Task.CompletedTask;
                }

                // 1. Check realm_access in ID Token claims
                var realmAccessClaim = identity.FindFirst("realm_access")?.Value;

                // 2. If not in ID Token, extract from Access Token JWT
                if (string.IsNullOrWhiteSpace(realmAccessClaim) && !string.IsNullOrWhiteSpace(context.TokenEndpointResponse?.AccessToken))
                {
                    try
                    {
                        var handler = new JwtSecurityTokenHandler();
                        var jwt = handler.ReadJwtToken(context.TokenEndpointResponse.AccessToken);
                        realmAccessClaim = jwt.Claims.FirstOrDefault(c => c.Type == "realm_access")?.Value;

                        // Also extract any direct role claims from access token
                        foreach (var claim in jwt.Claims.Where(c => c.Type == "roles" || c.Type == "role" || c.Type == ClaimTypes.Role))
                        {
                            if (!identity.HasClaim(ClaimTypes.Role, claim.Value))
                            {
                                identity.AddClaim(new Claim(ClaimTypes.Role, claim.Value));
                            }
                        }
                    }
                    catch { }
                }

                // 3. Parse realm_access JSON if present
                if (!string.IsNullOrWhiteSpace(realmAccessClaim))
                {
                    try
                    {
                        var realmAccess = JsonSerializer.Deserialize<JsonElement>(realmAccessClaim);
                        if (realmAccess.ValueKind == JsonValueKind.Object &&
                            realmAccess.TryGetProperty("roles", out var roles) &&
                            roles.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var role in roles.EnumerateArray()
                                .Select(item => item.GetString())
                                .Where(item => !string.IsNullOrWhiteSpace(item)))
                            {
                                if (!identity.HasClaim(ClaimTypes.Role, role!))
                                {
                                    identity.AddClaim(new Claim(ClaimTypes.Role, role!));
                                }
                            }
                        }
                    }
                    catch { }
                }

                // 4. Default SuperAdmin Fallback by Email
                var email = identity.FindFirst(ClaimTypes.Email)?.Value 
                            ?? identity.FindFirst("email")?.Value 
                            ?? identity.FindFirst("preferred_username")?.Value;

                if (!string.IsNullOrWhiteSpace(email) && 
                    (email.Equals("kadiryilmaz.dev@gmail.com", StringComparison.OrdinalIgnoreCase) ||
                     email.Equals(builder.Configuration["ADMIN_EMAIL"], StringComparison.OrdinalIgnoreCase)))
                {
                    if (!identity.HasClaim(ClaimTypes.Role, "admin"))
                    {
                        identity.AddClaim(new Claim(ClaimTypes.Role, "admin"));
                    }
                    if (!identity.HasClaim(ClaimTypes.Role, "user"))
                    {
                        identity.AddClaim(new Claim(ClaimTypes.Role, "user"));
                    }
                }

                return Task.CompletedTask;
            }
        };
    });

// Session
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(2);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// AspNetCoreHero ToastNotification
builder.Services.AddNotyf(config =>
{
    config.DurationInSeconds = 5;
    config.IsDismissable = true;
    config.Position = NotyfPosition.BottomRight;
});

// MVC
builder.Services.AddControllersWithViews();

// Routing - SEO iÃ§in tÃ¼m URL'lerin kÃ¼Ã§Ã¼k harf olmasÄ±nÄ± saÄŸlar
builder.Services.AddRouting(options =>
{
    options.LowercaseUrls = true;
    options.ConstraintMap.Add("productSlug", typeof(GameGaraj.WebUI.Extensions.ProductSlugConstraint));
    options.ConstraintMap.Add("categorySlug", typeof(GameGaraj.WebUI.Extensions.CategorySlugConstraint));
});

// Proxy'lerden gelen X-Forwarded-Proto ve X-Forwarded-For baÅŸlÄ±klarÄ±nÄ± kabul etmesi iÃ§in
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// MassTransit
builder.Services.AddMassTransit(x =>
{
    // SignalR dağıtımı: Her WebUI pod'u kendi tarayıcı bağlantılarına push yapabilmek için
    // event'in bir kopyasını almalı. Paylaşılan kuyruk (competing consumers) yerine pod başına
    // geçici (auto-delete) kuyruk kullanılır → fan-out.
    var signalRInstanceId = Environment.MachineName.ToLowerInvariant();

    x.AddConsumer<GameGaraj.WebUI.Consumers.QuestionCreatedWebConsumer>()
        .Endpoint(e => { e.InstanceId = signalRInstanceId; e.Temporary = true; });
    x.AddConsumer<GameGaraj.WebUI.Consumers.QuestionAnsweredWebConsumer>()
        .Endpoint(e => { e.InstanceId = signalRInstanceId; e.Temporary = true; });
    x.AddConsumer<GameGaraj.WebUI.Consumers.QuestionDeletedWebConsumer>()
        .Endpoint(e => { e.InstanceId = signalRInstanceId; e.Temporary = true; });

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host(builder.Configuration["RabbitMQUrl"], "/", host =>
        {
            host.Username("guest");
            host.Password("guest");
        });

        cfg.ConfigureEndpoints(context);
    });
});

// Chaos Management Engine
builder.Services.AddChaosServices();

// Real-Time SignalR Pipeline Telemetry & Discussion
builder.Services.AddSignalR();
builder.Services.AddSingleton<IPipelineNotifier, PipelineNotifier>();

var app = builder.Build();


// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseForwardedHeaders();

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseSession();

app.UseAuthentication();
app.UseAuthorization();

app.UseNotyf();

app.UsePrometheusMetrics();

// Custom Request Logging Ekle

// Map SignalR Hubs
app.MapHub<GameGaraj.WebUI.Hubs.PipelineHub>("/hubs/pipeline");
app.MapHub<GameGaraj.WebUI.Hubs.DiscussionHub>("/hubs/discussion");

// SEO Routes - Hepsiburada tarzÄ± (Ã¶ncelik sÄ±rasÄ±na gÃ¶re)
app.MapControllerRoute(
    name: "search",
    pattern: "ara",
    defaults: new { controller = "Product", action = "Search" });

app.MapControllerRoute(
    name: "product-detail-seo",
    pattern: "{slug:productSlug}",
    defaults: new { controller = "Product", action = "Detail" });

app.MapControllerRoute(
    name: "category-seo",
    pattern: "{slug:categorySlug}",
    defaults: new { controller = "Product", action = "Category" });

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

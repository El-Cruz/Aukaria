using System.Security.Claims;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OAuth;

namespace Aukaria.Api.Auth;

public static class AukariaAuthExtensions
{
    public const string SessionScheme = "Aukaria.Jwt";
    public const string OAuthCookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string ClaimEmpresaId = "EmpresaId";

    public static IServiceCollection AddAukariaAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddSingleton<JwtTokenService>();

        var googleClientId = configuration["Authentication:Google:ClientId"] ?? string.Empty;
        var googleClientSecret = configuration["Authentication:Google:ClientSecret"] ?? string.Empty;
        if (!environment.IsDevelopment())
        {
            _ = ObtenerClaveFirma(configuration, environment);
        }

        Action<JwtBearerOptions> configurarJwt = jwt =>
        {
            jwt.RequireHttpsMetadata = false;
            jwt.SaveToken = true;
            jwt.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = configuration["Authentication:Jwt:Issuer"] ?? "Aukaria.Api",
                ValidateAudience = true,
                ValidAudience = configuration["Authentication:Jwt:Audience"] ?? "Aukaria.Web",
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = ObtenerClaveFirma(configuration, environment),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        };

        var authenticationBuilder = services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = SessionScheme;
                options.DefaultChallengeScheme = SessionScheme;
                options.DefaultScheme = SessionScheme;
            })
            .AddCookie(OAuthCookieScheme, cookie =>
            {
                cookie.Cookie.Name = "Aukaria.OAuth";
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.HttpOnly = true;
                cookie.SlidingExpiration = true;
                cookie.ExpireTimeSpan = TimeSpan.FromDays(7);
                cookie.LoginPath = "/api/auth/login";
            })
            .AddJwtBearer(SessionScheme, configurarJwt)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, configurarJwt);

        if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
        {
            authenticationBuilder.AddGoogle(GoogleDefaults.AuthenticationScheme, google =>
            {
                google.ClientId = googleClientId;
                google.ClientSecret = googleClientSecret;
                google.CallbackPath = "/api/auth/signin-google";
                google.SignInScheme = OAuthCookieScheme;

                // CRÍTICO PARA RENDER / DOCKER:
                google.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
                google.CorrelationCookie.SameSite = SameSiteMode.None;

                google.Events.OnCreatingTicket = ctx => CrearSesionDesdeProviderAsync(ctx, "google", configuration);
                google.Events.OnRemoteFailure = ctx => ManejarErrorOAuthAsync(ctx, configuration);
            });
        }

        return services;
    }

    private static async Task CrearSesionDesdeProviderAsync(
        OAuthCreatingTicketContext context,
        string provider,
        IConfiguration configuration)
    {
        string sub = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        string email = context.Principal?.FindFirstValue(ClaimTypes.Email)
                       ?? context.Principal?.FindFirstValue("email")
                       ?? context.Principal?.FindFirstValue("preferred_username")
                       ?? context.Principal?.FindFirstValue(ClaimTypes.Upn)
                       ?? string.Empty;
        string nombre = context.Principal?.FindFirstValue(ClaimTypes.Name)
                        ?? context.Principal?.FindFirstValue("name")
                        ?? email.Split('@')[0];

        if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(email))
        {
            context.Fail("No se pudo obtener la identidad del proveedor.");
            return;
        }

        var authService = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
        Guid empresaId = ObtenerEmpresaIdPorDefecto(configuration);
        Usuario? usuario = await authService.ObtenerOCrearPorProviderAsync(
            provider, email.ToLowerInvariant(), nombre, sub, empresaId, context.HttpContext.RequestAborted);

        if (usuario is null)
        {
            context.Fail("No se pudo crear el usuario.");
            return;
        }

        var jwt = context.HttpContext.RequestServices.GetRequiredService<JwtTokenService>();
        string token = jwt.Generar(
            new IniciarSesionUsuario(usuario.Id, usuario.Nombre, usuario.Email, usuario.EmpresaId));

        string frontend = ObtenerFrontendUrl(configuration);
        string separador = frontend.Contains('?') ? "&" : "?";
        context.Properties.RedirectUri = $"{frontend}{separador}token={Uri.EscapeDataString(token)}";
    }

    private static Task ManejarErrorOAuthAsync(RemoteFailureContext context, IConfiguration configuration)
    {
        string frontend = ObtenerFrontendUrl(configuration);
        string separador = frontend.Contains('?') ? "&" : "?";
        string error = context.Failure?.Message ?? "Error de autenticación con el proveedor externo.";
        context.Response.Redirect($"{frontend}{separador}authError={Uri.EscapeDataString(error)}");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public static string ObtenerFrontendUrl(IConfiguration configuration)
    {
        string? frontend = configuration["Authentication:RedirectToFrontend"];
        if (string.IsNullOrWhiteSpace(frontend)) frontend = configuration["FrontendUrl"];
        if (string.IsNullOrWhiteSpace(frontend)) frontend = Environment.GetEnvironmentVariable("FRONTEND_URL");
        if (string.IsNullOrWhiteSpace(frontend)) frontend = "https://aukaria.com";
        frontend = frontend.TrimEnd('/');
        if (!frontend.StartsWith("http", StringComparison.OrdinalIgnoreCase)) frontend = "https://aukaria.com";
        return frontend;
    }

    public static Guid ObtenerEmpresaIdPorDefecto(IConfiguration configuration)
    {
        string valor = configuration["Authentication:EmpresaIdPorDefecto"] ?? "11111111-1111-1111-1111-111111111111";
        return Guid.TryParse(valor, out Guid id) ? id : Guid.Parse("11111111-1111-1111-1111-111111111111");
    }

    public static Microsoft.IdentityModel.Tokens.SymmetricSecurityKey ObtenerClaveFirma(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        string? secret = configuration["Authentication:Jwt:Secret"];

        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            {
                throw new InvalidOperationException(
                    "Authentication:Jwt:Secret debe configurarse con al menos 32 caracteres en entornos que no sean Development.");
            }
        }
        else if (string.IsNullOrWhiteSpace(secret))
        {
            secret = "DevOnlySecret_NoUsarEnProduccion_1234567890";
        }

        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(secret);
        if (bytes.Length < 32)
        {
            bytes = System.Security.Cryptography.SHA256.HashData(bytes);
        }
        return new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(bytes);
    }
}

public sealed record IniciarSesionUsuario(Guid Id, string Nombre, string Email, Guid EmpresaId);

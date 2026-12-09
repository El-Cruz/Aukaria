using System.Security.Claims;
using Aukaria.Api.Auth;
using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Aukaria.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IUsuarioRepository _usuarioRepository;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        IUsuarioRepository usuarioRepository,
        IConfiguration configuration,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _usuarioRepository = usuarioRepository;
        _configuration = configuration;
        _logger = logger;
    }

    [HttpGet("providers")]
    [AllowAnonymous]
    public async Task<IActionResult> ObtenerProveedoresConfigurados()
    {
        return Ok(new
        {
            google = await EsquemaRegistradoAsync(GoogleDefaults.AuthenticationScheme)
        });
    }

    [HttpGet("login-google")]
    public async Task<IActionResult> LoginGoogle([FromQuery] string? returnUrl = null)
    {
        if (!await EsquemaRegistradoAsync(GoogleDefaults.AuthenticationScheme))
        {
            _logger.LogWarning("Intento de login con Google sin credenciales configuradas.");
            return RedirigirErrorAlFrontend("El inicio de sesión con Google no está configurado.");
        }

        string redirect = ValidarReturnUrl(returnUrl);
        var props = new AuthenticationProperties { RedirectUri = redirect };
        return Challenge(props, GoogleDefaults.AuthenticationScheme);
    }

    private IActionResult RedirigirErrorAlFrontend(string mensaje)
    {
        string frontend = AukariaAuthExtensions.ObtenerFrontendUrl(_configuration);
        string separador = frontend.Contains('?') ? "&" : "?";
        return Redirect($"{frontend}{separador}authError={Uri.EscapeDataString(mensaje)}");
    }

    private static string ValidarReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        return Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
            ? returnUrl
            : "/";
    }

    private async Task<bool> EsquemaRegistradoAsync(string scheme)
    {
        var provider = HttpContext.RequestServices.GetService<IAuthenticationSchemeProvider>();
        if (provider is null)
        {
            return false;
        }

        return await provider.GetSchemeAsync(scheme) is not null;
    }

    [HttpPost("solicitar-otp")]
    [AllowAnonymous]
    [EnableRateLimiting("OtpRateLimit")]
    public async Task<IActionResult> SolicitarOtp([FromBody] SolicitarOtpRequestDto request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return BadRequest("Ingresa un correo válido.");
        }

        await _authService.SolicitarOtpAsync(request, cancellationToken);
        return Ok(new { mensaje = "Código enviado a tu correo." });
    }

    [HttpPost("verificar-otp")]
    [AllowAnonymous]
    [EnableRateLimiting("OtpRateLimit")]
    public async Task<IActionResult> VerificarOtp([FromBody] VerificarOtpRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            UsuarioSesionDto usuario = await _authService.VerificarOtpAsync(request, cancellationToken);

            var jwt = HttpContext.RequestServices.GetRequiredService<JwtTokenService>();
            string token = jwt.Generar(
                new IniciarSesionUsuario(usuario.Id, usuario.Nombre, usuario.Email, usuario.EmpresaId));

            return Ok(new { token, usuario });
        }
        catch (OtpInvalidoException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> ObtenerUsuarioActual(CancellationToken cancellationToken)
    {
        string? usuarioId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(usuarioId) || !Guid.TryParse(usuarioId, out Guid id))
        {
            return Unauthorized();
        }

        Usuario? usuario = await _usuarioRepository.ObtenerPorIdAsync(id, cancellationToken);
        if (usuario is null || !usuario.Activo)
        {
            return Unauthorized();
        }

        var empresa = await _usuarioRepository.ObtenerEmpresaPorIdAsync(usuario.EmpresaId, cancellationToken);
        string? empresaNombre = empresa?.Nombre;

        return Ok(new UsuarioSesionDto
        {
            Id = usuario.Id,
            EmpresaId = usuario.EmpresaId,
            Nombre = usuario.Nombre,
            Email = usuario.Email,
            Provider = usuario.Provider,
            Rol = usuario.Rol,
            EmailConfirmado = usuario.EmailConfirmado,
            EmpresaNombre = empresaNombre
        });
    }

    [Authorize]
    [HttpPost("logout")]
    public IActionResult Logout()
    {
        return Ok(new { mensaje = "Sesión cerrada." });
    }
}

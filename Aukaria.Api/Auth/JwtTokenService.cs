using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Aukaria.Api.Auth;

public sealed class JwtTokenService
{
    private readonly Microsoft.IdentityModel.Tokens.SymmetricSecurityKey _clave;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _expiracion;

    public JwtTokenService(IConfiguration configuration, IHostEnvironment environment)
    {
        _clave = AukariaAuthExtensions.ObtenerClaveFirma(configuration, environment);
        _issuer = configuration["Authentication:Jwt:Issuer"] ?? "Aukaria.Api";
        _audience = configuration["Authentication:Jwt:Audience"] ?? "Aukaria.Web";
        double dias = double.TryParse(configuration["Authentication:Jwt:DiasExpiracion"], out double d) ? d : 7;
        _expiracion = TimeSpan.FromDays(dias);
    }

    public string Generar(IniciarSesionUsuario usuario)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
            new(ClaimTypes.Name, usuario.Nombre),
            new(ClaimTypes.Email, usuario.Email),
            new(AukariaAuthExtensions.ClaimEmpresaId, usuario.EmpresaId.ToString())
        };

        var credenciales = new SigningCredentials(_clave, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.Add(_expiracion),
            signingCredentials: credenciales);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

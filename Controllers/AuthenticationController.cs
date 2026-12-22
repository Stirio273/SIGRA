using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIGRA.Services;

namespace SIGRA.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AuthenticationController : ControllerBase
{
    private readonly IUserAuthenticationService _authService;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IUtilisateurService _utilisateurService;

    public AuthenticationController(
        IUserAuthenticationService authService,
        IJwtTokenService jwtTokenService,
        IUtilisateurService utilisateurService)
    {
        _authService = authService;
        _jwtTokenService = jwtTokenService;
        _utilisateurService = utilisateurService;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest req, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrEmpty(req.Password))
            return BadRequest(new { message = "Email et mot de passe requis." });

        var user = await _authService.ValidateCredentialsAsync(req.Email, req.Password, cancellationToken);
        if (user == null)
            return Unauthorized(new { message = "Email ou mot de passe incorrect." });

        var role = user.IdRoleNavigation?.Libelle;
        if (string.IsNullOrEmpty(role))
            return Unauthorized(new { message = "Aucun rôle associé à cet utilisateur." });

        var (token, expiresAt) = _jwtTokenService.GenerateToken(user, role);

        return Ok(new LoginResponse(
            token,
            expiresAt,
            user.UserGuid,
            user.Email,
            user.Nom,
            user.Prenom,
            role));
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken cancellationToken)
    {
        var username = User.Identity?.Name;
        if (string.IsNullOrEmpty(username))
            return Unauthorized();

        var user = await _authService.GetAuthorizedUserAsync(username);
        if (user == null)
            return Unauthorized();

        var result = await _utilisateurService.ChangePasswordAsync(
            user.IdUtilisateur,
            req.MotDePasseActuel,
            req.NouveauMotDePasse,
            cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToHttpResult();
    }

    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile()
    {
        var username = User.Identity?.Name ?? "Unknown";
        var user = await _authService.GetAuthorizedUserAsync(username);

        if (user == null)
        {
            return NotFound(new { Message = "User not found." });
        }

        return Ok(new
        {
            UserGuid = user.UserGuid,
            User = User.Identity?.Name,
            Type = User.Identity?.AuthenticationType,
            Role = user.IdRoleNavigation?.Libelle
        });
    }

    [HttpGet("public")]
    [AllowAnonymous]
    public IActionResult PublicEndpoint()
    {
        return Ok(new { Message = "This endpoint is public." });
    }
}

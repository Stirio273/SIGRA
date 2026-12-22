using SIGRA.Controllers;
using SIGRA.Data.Models;
using SIGRA.Data.Repositories;
using SIGRA.Domain;
using SIGRA.Domain.Exceptions;

namespace SIGRA.Services;

public class UtilisateurService : IUtilisateurService
{
    private readonly IUtilisateurRepository _utilisateurRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ILogger<UtilisateurService> _logger;

    public UtilisateurService(
        IUtilisateurRepository utilisateurRepository,
        IRoleRepository roleRepository,
        IPasswordHasher passwordHasher,
        ILogger<UtilisateurService> logger)
    {
        _utilisateurRepository = utilisateurRepository;
        _roleRepository = roleRepository;
        _passwordHasher = passwordHasher;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Utilisateur>> GetActiveTechnicians()
    {
        return await _utilisateurRepository.GetActiveTechnicians();
    }

    public async Task<Utilisateur> CreateAsync(CreateUtilisateurRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Email))
            throw new ValidationException("L'email est requis.");

        if (string.IsNullOrWhiteSpace(req.MotDePasse) || req.MotDePasse.Length < 8)
            throw new ValidationException("Le mot de passe doit contenir au moins 8 caractères.");

        var email = req.Email.Trim();
        var utilisateur = new Utilisateur
        {
            IdentifiantAd = email,
            Nom = "",
            Prenom = "",
            Email = email,
            MotDePasseHash = _passwordHasher.Hash(req.MotDePasse),
            IdRole = req.IdRole,
            Actif = true,
            DateSynchronisation = DateTime.UtcNow
        };

        return await _utilisateurRepository.CreateAsync(utilisateur);
    }

    public async Task<Utilisateur?> GetByIdAsync(int id)
    {
        return await _utilisateurRepository.GetByIdAsync(id);
    }

    public async Task<Utilisateur?> GetByEmailAsync(string email)
    {
        return await _utilisateurRepository.GetByEmailAsync(email);
    }

    public async Task<IReadOnlyList<Utilisateur>> GetAllAsync()
    {
        return await _utilisateurRepository.GetAllAsync();
    }

    public async Task<bool> UpdateAsync(int id, UpdateUtilisateurRequest req)
    {
        var utilisateur = await _utilisateurRepository.GetByIdAsync(id);
        if (utilisateur == null)
            return false;

        utilisateur.IdentifiantAd = req.IdentifiantAd;
        utilisateur.Nom = req.Nom;
        utilisateur.Prenom = req.Prenom;
        utilisateur.Email = req.Email;
        utilisateur.IdRole = req.IdRole;
        utilisateur.Actif = req.Actif;
        utilisateur.DateDesactivation = req.DateDesactivation;
        utilisateur.DateSynchronisation = DateTime.UtcNow;

        await _utilisateurRepository.UpdateAsync(utilisateur);
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await _utilisateurRepository.DeleteAsync(id);
        return true;
    }

    public async Task<Result> ChangeRoleAsync(int id, int idRole, CancellationToken cancellationToken = default)
    {
        var utilisateur = await _utilisateurRepository.GetByIdAsync(id, cancellationToken);
        if (utilisateur == null)
            return Result.Failure($"Utilisateur {id} introuvable.", ErrorType.NotFound);

        var role = await _roleRepository.GetByIdAsync(idRole, cancellationToken);
        if (role == null)
            return Result.Failure($"Rôle {idRole} introuvable.", ErrorType.Unprocessable);

        if (utilisateur.IdRole == idRole)
            return Result.Success();

        var ancienRole = utilisateur.IdRole;
        utilisateur.IdRole = idRole;
        await _utilisateurRepository.UpdateAsync(utilisateur, cancellationToken);

        _logger.LogInformation("Rôle de l'utilisateur {UserId} modifié de {OldRoleId} à {NewRoleId} ({RoleLibelle})",
            id, ancienRole, idRole, role.Libelle);

        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(int id, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(currentPassword))
            return Result.Failure("Le mot de passe actuel est requis.", ErrorType.BadRequest);

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            return Result.Failure("Le nouveau mot de passe doit contenir au moins 8 caractères.", ErrorType.BadRequest);

        var utilisateur = await _utilisateurRepository.GetByIdAsync(id, cancellationToken);
        if (utilisateur == null)
            return Result.Failure($"Utilisateur {id} introuvable.", ErrorType.NotFound);

        if (!_passwordHasher.Verify(currentPassword, utilisateur.MotDePasseHash))
            return Result.Failure("Mot de passe actuel incorrect.", ErrorType.BadRequest);

        utilisateur.MotDePasseHash = _passwordHasher.Hash(newPassword);
        await _utilisateurRepository.UpdateAsync(utilisateur, cancellationToken);

        _logger.LogInformation("Mot de passe de l'utilisateur {UserId} modifié.", id);

        return Result.Success();
    }
}

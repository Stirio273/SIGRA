using SIGRA.Controllers;
using SIGRA.Data.Models;
using SIGRA.Domain;

namespace SIGRA.Services;

public interface IUtilisateurService
{
    Task<IReadOnlyList<Utilisateur>> GetActiveTechnicians();
    Task<Utilisateur> CreateAsync(CreateUtilisateurRequest req);
    Task<Utilisateur?> GetByIdAsync(int id);
    Task<Utilisateur?> GetByEmailAsync(string email);
    Task<IReadOnlyList<Utilisateur>> GetAllAsync();
    Task<bool> UpdateAsync(int id, UpdateUtilisateurRequest req);
    Task<bool> DeleteAsync(int id);
    Task<Result> ChangeRoleAsync(int id, int idRole, CancellationToken cancellationToken = default);
    Task<Result> ChangePasswordAsync(int id, string currentPassword, string newPassword, CancellationToken cancellationToken = default);
}

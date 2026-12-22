using SIGRA.Data.Models;

namespace SIGRA.Services;

public interface IJwtTokenService
{
    (string Token, DateTime ExpiresAt) GenerateToken(Utilisateur user, string role);
}

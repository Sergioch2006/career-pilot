using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Services;

/// <summary>
/// Perfil ativo explícito: exatamente um perfil com IsActive = true sempre
/// que existir algum perfil. Análise de vaga, aba Entrevista e pergunta
/// manual usam o ativo; ATS, guia e resposta ao recrutador usam o perfil
/// gravado na vaga. Nada mais cai no "maior Id" silenciosamente — a única
/// exceção é a migração inicial, que promove o maior Id (comportamento
/// anterior) quando nenhum perfil está marcado.
/// </summary>
public static class ActiveProfileResolver
{
    public static async Task<UserProfile?> GetActiveAsync(
        CareerPilotDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var active = await dbContext.UserProfiles
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (active is not null)
        {
            return active;
        }

        // Migração: banco anterior ao conceito de perfil ativo.
        var candidate = await dbContext.UserProfiles
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (candidate is null)
        {
            return null;
        }

        candidate.IsActive = true;
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.Entry(candidate).State = EntityState.Detached;
        return candidate;
    }

    /// <summary>Perfil explícito quando informado; senão, o ativo.</summary>
    public static async Task<UserProfile?> ResolveAsync(
        CareerPilotDbContext dbContext,
        int? explicitProfileId,
        CancellationToken cancellationToken = default)
    {
        if (explicitProfileId.HasValue)
        {
            return await dbContext.UserProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == explicitProfileId.Value, cancellationToken);
        }

        return await GetActiveAsync(dbContext, cancellationToken);
    }

    public static async Task<UserProfile?> SetActiveAsync(
        CareerPilotDbContext dbContext,
        int profileId,
        CancellationToken cancellationToken = default)
    {
        var profile = await dbContext.UserProfiles
            .FirstOrDefaultAsync(p => p.Id == profileId, cancellationToken);

        if (profile is null)
        {
            return null;
        }

        await dbContext.UserProfiles
            .Where(p => p.IsActive && p.Id != profileId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false), cancellationToken);

        profile.IsActive = true;
        await dbContext.SaveChangesAsync(cancellationToken);
        return profile;
    }
}

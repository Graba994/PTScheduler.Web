using Microsoft.EntityFrameworkCore;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

public class SessionTypeService(IDbContextFactory<ApplicationDbContext> dbFactory) : ISessionTypeService
{
    public async Task<List<SessionTypeDto>> GetAllAsync(bool includeInactive = false)
    {
        await using var db = dbFactory.CreateDbContext();
        var query = db.SessionTypes.AsQueryable();
        if (!includeInactive) query = query.Where(t => t.IsActive);
        var types = await query.OrderBy(t => t.Name).ToListAsync();

        var ids = types.Select(t => t.Id).ToList();
        var counts = await db.Sessions
            .Where(s => ids.Contains(s.SessionTypeId))
            .GroupBy(s => s.SessionTypeId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var classTypes = (await db.GroupClasses.Select(g => g.SessionTypeId).Distinct().ToListAsync()).ToHashSet();
        return types.Select(t =>
        {
            var d = MapToDto(t, counts.GetValueOrDefault(t.Id, 0));
            d.ForGroupClass = classTypes.Contains(t.Id);
            return d;
        }).ToList();
    }

    public async Task<SessionTypeDto> CreateAsync(CreateSessionTypeDto dto)
    {
        await using var db = dbFactory.CreateDbContext();
        var entity = new SessionType
        {
            Name = dto.Name.Trim(),
            DurationMinutes = dto.DurationMinutes,
            IsGroup = dto.IsGroup,
            MaxParticipants = dto.IsGroup ? dto.MaxParticipants : null,
            IsPair = dto.IsPair && !dto.IsGroup,
            SinglePrice = dto.SinglePrice is > 0 ? Math.Round(dto.SinglePrice.Value, 2) : null,
            RequiresPackage = dto.RequiresPackage,
            IsActive = true
        };
        db.SessionTypes.Add(entity);
        await db.SaveChangesAsync();
        return MapToDto(entity, 0);
    }

    public async Task UpdateAsync(int id, CreateSessionTypeDto dto)
    {
        await using var db = dbFactory.CreateDbContext();
        var entity = await db.SessionTypes.FindAsync(id)
            ?? throw new InvalidOperationException("Typ sesji nie istnieje.");
        entity.Name = dto.Name.Trim();
        entity.DurationMinutes = dto.DurationMinutes;
        entity.IsGroup = dto.IsGroup;
        entity.MaxParticipants = dto.IsGroup ? dto.MaxParticipants : null;
        entity.IsPair = dto.IsPair && !dto.IsGroup;
        entity.SinglePrice = dto.SinglePrice is > 0 ? Math.Round(dto.SinglePrice.Value, 2) : null;
        entity.RequiresPackage = dto.RequiresPackage;
        await db.SaveChangesAsync();
    }

    public async Task SetActiveAsync(int id, bool isActive)
    {
        await using var db = dbFactory.CreateDbContext();
        var entity = await db.SessionTypes.FindAsync(id)
            ?? throw new InvalidOperationException("Typ sesji nie istnieje.");
        entity.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private static SessionTypeDto MapToDto(SessionType t, int sessionCount) => new()
    {
        Id = t.Id,
        Name = t.Name,
        DurationMinutes = t.DurationMinutes,
        IsGroup = t.IsGroup,
        MaxParticipants = t.MaxParticipants,
        IsPair = t.IsPair,
        SinglePrice = t.SinglePrice,
        RequiresPackage = t.RequiresPackage,
        IsActive = t.IsActive,
        SessionCount = sessionCount
    };
}

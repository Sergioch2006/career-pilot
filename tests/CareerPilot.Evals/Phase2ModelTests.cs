using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CareerPilot.Evals;

public class Phase2ModelTests
{
    [Fact]
    public void PipelineStatuses_ShouldValidateKnownValuesOnly()
    {
        Assert.True(PipelineStatuses.IsValid(PipelineStatuses.Nova));
        Assert.True(PipelineStatuses.IsValid(PipelineStatuses.Candidatado));
        Assert.False(PipelineStatuses.IsValid("Qualquer"));
        Assert.False(PipelineStatuses.IsValid(null));
    }

    [Fact]
    public async Task Migrations_ShouldCreateSchemaWithOriginPipelineAndUniqueExternalId()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"careerpilot-phase2-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<CareerPilotDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            await using var db = new CareerPilotDbContext(options);
            await db.Database.MigrateAsync();

            var job = new JobOffer
            {
                Title = "Senior .NET Developer",
                Company = "Acme",
                Description = "Remote",
                ExternalId = "gmail:msg-123",
                SourceMailbox = "Gmail",
                SourcePlatform = "LinkedIn",
                SourceSubject = "Nova vaga",
                PipelineStatus = PipelineStatuses.Nova,
                WorkModel = "Remoto",
                TriageVerdict = "Elegível"
            };
            db.JobOffers.Add(job);
            await db.SaveChangesAsync();

            db.JobPipelineStatusHistories.Add(new JobPipelineStatusHistory
            {
                JobOfferId = job.Id,
                FromStatus = null,
                ToStatus = PipelineStatuses.Nova,
                Note = "Vaga criada"
            });
            await db.SaveChangesAsync();

            var saved = await db.JobOffers.AsNoTracking().SingleAsync();
            Assert.Equal("Gmail", saved.SourceMailbox);
            Assert.Equal(PipelineStatuses.Nova, saved.PipelineStatus);
            Assert.Equal(1, await db.JobPipelineStatusHistories.CountAsync());

            // ExternalId duplicado deve ser rejeitado pelo índice único.
            db.JobOffers.Add(new JobOffer
            {
                Title = "Duplicada",
                Company = "Acme",
                Description = "Remote",
                ExternalId = "gmail:msg-123"
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}

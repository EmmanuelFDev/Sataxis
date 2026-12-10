using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public enum AgileCommand
{
    UpsertTribe,
    UpsertSquad,
    UpsertChapter,
    UpsertGuild,
    UpsertRole,
    UpsertStructureRoleConfiguration,
    DeleteStructureRoleConfiguration,
    UpsertAssignment,
    RetireTestData,
    PurgeTestData
}

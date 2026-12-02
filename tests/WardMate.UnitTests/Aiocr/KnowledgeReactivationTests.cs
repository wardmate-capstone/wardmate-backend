using WardMate.Services.AIOCR.Domain;

namespace WardMate.UnitTests.Aiocr;

// KB-STALE-02: Đồng bộ bật lại nguồn thủ tục mà hệ thống đã tắt vì thủ tục bị ẩn; nguồn tắt tay giữ nguyên.
public sealed class KnowledgeReactivationTests
{
    private static KnowledgeDocument Doc(bool active, string? reason, string source = KnowledgeSourceTypes.Procedure) =>
        new() { SourceType = source, IsActive = active, InactiveReason = reason, Status = KnowledgeStatuses.Embedded, ChunkCount = 4 };

    [Fact]
    public void Source_turned_off_because_procedure_was_hidden_is_reactivated_without_touching_chunks()
    {
        var doc = Doc(false, KnowledgeInactiveReasons.ProcedureUnpublished);
        Assert.True(KnowledgeInactiveReasons.ReactivateIfPublishedAgain(doc));
        Assert.True(doc.IsActive);
        Assert.Null(doc.InactiveReason);
        Assert.Equal(KnowledgeStatuses.Embedded, doc.Status);
        Assert.Equal(4, doc.ChunkCount);
    }

    [Theory]
    [InlineData(false, KnowledgeInactiveReasons.Manual, KnowledgeSourceTypes.Procedure)]
    [InlineData(false, null, KnowledgeSourceTypes.Procedure)]
    [InlineData(true, null, KnowledgeSourceTypes.Procedure)]
    [InlineData(false, KnowledgeInactiveReasons.ProcedureUnpublished, KnowledgeSourceTypes.ManualText)]
    public void Other_sources_are_left_as_they_are(bool active, string? reason, string source)
    {
        var doc = Doc(active, reason, source);
        Assert.False(KnowledgeInactiveReasons.ReactivateIfPublishedAgain(doc));
        Assert.Equal(active, doc.IsActive);
        Assert.Equal(reason, doc.InactiveReason);
    }

    [Fact]
    public void Deactivate_records_the_reason()
    {
        var doc = Doc(true, null);
        KnowledgeInactiveReasons.Deactivate(doc, KnowledgeInactiveReasons.Manual);
        Assert.False(doc.IsActive);
        Assert.Equal(KnowledgeInactiveReasons.Manual, doc.InactiveReason);
        Assert.False(KnowledgeInactiveReasons.ReactivateIfPublishedAgain(doc));
    }
}

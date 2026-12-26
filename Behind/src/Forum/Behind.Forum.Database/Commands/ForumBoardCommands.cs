using Behind.Common;
using Behind.Common.Database;
using Behind.Forum.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.Database.Commands;

public sealed class ForumBoardCommands(IForumContext context) : VersionedCommands<ForumBoard, ForumBoard>(context)
{
    private Guid? _categoryId;
    private ForumBoardCategory? _category;

    public async Task<VersionedSaveResult> Save(
        Guid? id,
        ForumBoard draft,
        Guid? categoryId,
        CancellationToken cancellationToken = default)
    {
        _categoryId = categoryId;
        return id is { } key
            ? await base.Update(key, draft, cancellationToken)
            : await base.Create(draft, cancellationToken);
    }

    protected override ForumBoard Build(ForumBoard draft)
    {
        var entity = draft with
        {
            Name = draft.Name.Trim(),
            Description = draft.Description.Trim(),
            Category = _category.ToOption()
        };
        Database.Entry(entity).Property<Guid?>("CategoryId").CurrentValue = _categoryId;
        return entity;
    }

    protected override Task<Option<string>> Validate(Guid key, ForumBoard draft, CancellationToken cancellationToken) =>
        ValidateDraft(draft, cancellationToken);

    private async Task<Option<string>> ValidateDraft(ForumBoard draft, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Length > 200 || draft.Description.Length > 2000
            || draft.Moderation is { } mode && !Enum.IsDefined(mode))
        {
            return Some("invalid");
        }

        _category = null;
        if (_categoryId is { } categoryId)
        {
            _category = await context.ForumBoardCategories.LatestOf(context.ForumBoardCategories).OfKey(categoryId)
                .FirstOrDefaultAsync(cancellationToken);
            if (_category is null)
            {
                return Some("unknownCategory");
            }
        }

        return None;
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted();

        return await context.ForumPosts.AnyAsync(post => EF.Property<Guid>(post, "BoardId") == key, cancellationToken);
    }

}

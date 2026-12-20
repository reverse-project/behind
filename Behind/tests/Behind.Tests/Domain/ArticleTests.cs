using Behind.Core.Database;

namespace Behind.Tests.Domain;

public class ArticleTests
{
    [Fact]
    public void Article_KeepsItsFields()
    {
        var article = new Article("Title", "<p>short</p>", "<p>long</p>");

        Assert.Equal(("Title", "<p>short</p>", "<p>long</p>"), (article.Title, article.Summary, article.Content));
        Assert.Null(typeof(Article).GetProperty("Id"));
        Assert.Equal(nameof(Article), Article.EntityType);
    }

    [Fact]
    public void ArticleCategory_KeepsItsName()
    {
        Assert.Equal("Tutorials", new ArticleCategory("Tutorials").Name);
        Assert.Null(typeof(ArticleCategory).GetProperty("Id"));
        Assert.Equal(nameof(ArticleCategory), ArticleCategory.EntityType);
    }

    [Fact]
    public void GrantArea_ListsTheArticleArea()
    {
        Assert.Contains(GrantArea.Article, GrantArea.All);
        Assert.Contains("Article.Read", BuiltInAccess.GrantNames);
    }

    [Fact]
    public void ArticleDetail_DisplaysTheSummaryWhenThereIsNoContent()
    {
        var detail = new IArticleQueries.ArticleDetail(new VersionedKey<Guid>(Guid.NewGuid(), 1), "T", "<p>s</p>", " ", "A", None, None, None);

        Assert.Equal("<p>s</p>", detail.DisplayContent);
        Assert.Equal("<p>c</p>", (detail with { Content = "<p>c</p>" }).DisplayContent);
    }
}

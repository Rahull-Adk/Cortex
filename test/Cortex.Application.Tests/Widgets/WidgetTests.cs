using Cortex.Application.Authorization;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Widgets;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Cortex.Application.Tests.Widgets;

public class WidgetTests
{
    private readonly Mock<IWidgetRepository> _widgets = new();
    private readonly Mock<IOrganizationMembershipRepository> _memberships = new();
    private readonly Mock<IUnitOfWork> _unit = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _orgId = Guid.NewGuid();
    private WidgetService Service => new(_widgets.Object, _unit.Object,
        new OrganizationAuthorizer(_memberships.Object, NullLogger<OrganizationAuthorizer>.Instance),
        new SaveWidgetRequestValidator());
    private static SaveWidgetRequest Request => new("Help", "Hello", "#123ABC", "right", ["https://example.com"]);
    private Widget MakeWidget() => Widget.Create(_orgId, Request.Name, Request.Greeting,
        Request.PrimaryColor, Request.Position, Request.AllowedOrigins);
    private void Role(OrganizationRole role) => _memberships
        .Setup(x => x.FindActiveAsync(_orgId, _userId, It.IsAny<CancellationToken>()))
        .ReturnsAsync(OrganizationMembership.Create(_orgId, _userId, role));

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.Admin)]
    public async Task OwnerAndAdminCanCreate(OrganizationRole role)
    {
        Role(role);
        var result = await Service.SaveAsync(_userId, _orgId, Request, true);
        Assert.True(result.IsSuccess);
        _widgets.Verify(x => x.Add(It.Is<Widget>(w => w.OrganizationId == _orgId)), Times.Once);
        _unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
    [Fact]
    public async Task MemberCannotManage()
    {
        Role(OrganizationRole.Member);
        var result = await Service.SaveAsync(_userId, _orgId, Request, true);
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        _widgets.VerifyNoOtherCalls();
    }
    [Fact]
    public async Task AnotherOrganizationCannotBeRead()
    {
        Role(OrganizationRole.Owner);
        var result = await Service.GetAsync(_userId, Guid.NewGuid());
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        _widgets.VerifyNoOtherCalls();
    }
    [Fact]
    public async Task DuplicateCreateDoesNotSave()
    {
        Role(OrganizationRole.Owner);
        _widgets.Setup(x => x.FindByOrganizationAsync(_orgId, It.IsAny<CancellationToken>())).ReturnsAsync(MakeWidget());
        var result = await Service.SaveAsync(_userId, _orgId, Request, true);
        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        _unit.VerifyNoOtherCalls();
    }
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("https://example.com.evil.com")]
    [InlineData("https://sub.example.com")]
    [InlineData("https://example.com:444")]
    [InlineData("http://example.com")]
    public async Task MissingOrUnlistedOriginIsRejected(string? origin)
    {
        var widget = MakeWidget();
        _widgets.Setup(x => x.FindActiveByPublicIdAsync(widget.PublicId, It.IsAny<CancellationToken>())).ReturnsAsync(widget);
        var result = await Service.GetPublicConfigAsync(widget.PublicId, origin);
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }
    [Fact]
    public async Task AllowedOriginReceivesAppearance()
    {
        var widget = MakeWidget();
        _widgets.Setup(x => x.FindActiveByPublicIdAsync(widget.PublicId, It.IsAny<CancellationToken>())).ReturnsAsync(widget);
        var result = await Service.GetPublicConfigAsync(widget.PublicId, "https://example.com");
        Assert.True(result.IsSuccess);
        Assert.Equal("#123abc", result.Value.PrimaryColor);
    }
    [Fact]
    public async Task UnavailableWidgetIsNotFound()
    {
        var result = await Service.GetPublicConfigAsync("w_pub_missing", "https://example.com");
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }
    [Fact]
    public async Task RotationPersistsNewPublicId()
    {
        Role(OrganizationRole.Owner);
        var widget = MakeWidget();
        var original = widget.PublicId;
        _widgets.Setup(x => x.FindByOrganizationAsync(_orgId, It.IsAny<CancellationToken>())).ReturnsAsync(widget);
        var result = await Service.RotateAsync(_userId, _orgId);
        Assert.NotEqual(original, result.Value.PublicId);
        Assert.Equal(54, result.Value.PublicId.Length);
        _unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("https://example.com/path", false)]
    [InlineData("https://user:pass@example.com", false)]
    [InlineData("https://*.example.com", false)]
    [InlineData("https://example.com?x=1", false)]
    [InlineData("https://example.com#fragment", false)]
    [InlineData("http://example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    public void OriginValidation(string origin, bool valid) => Assert.Equal(valid, WidgetOrigin.IsValid(origin));

    [Fact]
    public void InvalidAppearanceAndNullOriginsAreRejected()
    {
        var result = new SaveWidgetRequestValidator().Validate(Request with
        {
            PrimaryColor = "red", Position = "top", AllowedOrigins = null!
        });
        Assert.False(result.IsValid);
    }
    [Fact]
    public async Task UpdateCanDisableWidget()
    {
        Role(OrganizationRole.Owner);
        var widget = MakeWidget();
        _widgets.Setup(x => x.FindByOrganizationAsync(_orgId, It.IsAny<CancellationToken>())).ReturnsAsync(widget);
        var result = await Service.SaveAsync(_userId, _orgId, Request with { IsEnabled = false }, false);
        Assert.True(result.IsSuccess);
        Assert.False(widget.IsEnabled);
    }
}

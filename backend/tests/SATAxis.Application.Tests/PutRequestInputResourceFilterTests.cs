using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PutRequestInputResourceFilterTests
{
    [Theory]
    [InlineData("{\"name\":\"Uno\",\"name\":\"Dos\"}")]
    [InlineData("{\"name\":\"Uno\",\"NAME\":\"Dos\"}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\",\"ROWVERSION\":\"AgIDBAUGBwg=\"}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{invalid}")]
    [InlineData("{\"values\":{\"Clave\":\"Uno\",\"CLAVE\":\"Dos\"}}")]
    [InlineData("{\"queues\":[{\"enabled\":true,\"Enabled\":false}]}")]
    public async Task InvalidOrDuplicatePutIsRejectedBeforeBinding(string json)
    {
        var (context, called) = await ExecuteAsync(json, typeof(PutCompanyRequest));
        Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.False(called);
        Assert.Equal(0, context.HttpContext.Request.Body.Position);
    }

    [Fact]
    public async Task ValidPutBodyIsRewoundForNormalRequiredAndTypeValidation()
    {
        var (context, called) = await ExecuteAsync("{\"name\":\"Uno\"}", typeof(PutCompanyRequest));
        Assert.Null(context.Result);
        Assert.True(called);
        Assert.Equal(0, context.HttpContext.Request.Body.Position);
    }

    [Theory]
    [InlineData("{\"requestedProperties\":[\"name\"]}")]
    [InlineData("{\"RequestedProperties\":null}")]
    [InlineData("{\"createdAt\":null}")]
    [InlineData("{\"isDeleted\":false}")]
    [InlineData("{\"campoAjeno\":1}")]
    public async Task IgnoredMetadataAndUnknownMembersAreRejectedBeforeBinding(string json)
    {
        var (context, called) = await ExecuteAsync(json, typeof(PutCompanyRequest));
        Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.False(called);
        Assert.Equal(0, context.HttpContext.Request.Body.Position);
    }

    [Fact]
    public async Task PatchKeepsItsOwnStrictConverter()
    {
        var (context, called) = await ExecuteAsync("{}", typeof(PatchRequest<PutCompanyRequest>));
        Assert.Null(context.Result);
        Assert.True(called);
    }

    [Theory]
    [InlineData(typeof(SyncSysUserGroupsRequest), "sysGroupIds")]
    [InlineData(typeof(SyncSysUserRolesRequest), "sysRoleIds")]
    [InlineData(typeof(SyncSysGroupRolesRequest), "sysRoleIds")]
    public async Task StrictCommandsReuseJsonValidationWithoutBecomingPutContracts(Type type, string field)
    {
        Assert.False(typeof(PutRequest).IsAssignableFrom(type));
        var accepted = await ExecuteAsync($"{{\"{field}\":[]}}", type);
        Assert.True(accepted.Called);
        Assert.Null(accepted.Context.Result);
        Assert.Equal(0, accepted.Context.HttpContext.Request.Body.Position);
        foreach (var body in new[]
        {
            $"{{\"{field}\":[],\"{field.ToUpperInvariant()}\":[]}}",
            $"{{\"{field}\":[],\"isSystemAssignment\":true}}",
            $"{{\"{field}\":[],\"source\":\"Internal\"}}"
        })
        {
            var rejected = await ExecuteAsync(body, type);
            Assert.False(rejected.Called);
            Assert.IsType<BadRequestObjectResult>(rejected.Context.Result);
            Assert.Equal(0, rejected.Context.HttpContext.Request.Body.Position);
        }
    }

    [Fact]
    public async Task UnmarkedCreateContractsKeepTheirExistingBinding()
    {
        var result = await ExecuteAsync("{invalid}", typeof(SaveSysGroupRequest));
        Assert.True(result.Called);
        Assert.Null(result.Context.Result);
    }

    [Fact]
    public async Task ConfiguredJsonNamesAndCaseSensitivityAreTheAuthority()
    {
        var options = new JsonOptions();
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = false;
        var resolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(PutCompanyRequest)) return;
            var name = info.Properties.Single(x => x.Name == "name");
            name.Name = "nombreVisible";
        });
        options.JsonSerializerOptions.TypeInfoResolver = resolver;
        var accepted = await ExecuteAsync("{\"nombreVisible\":\"Empresa\"}", typeof(PutCompanyRequest), options);
        Assert.True(accepted.Called); Assert.Null(accepted.Context.Result);
        foreach (var body in new[] { "{\"name\":\"Empresa\"}", "{\"NOMBREVISIBLE\":\"Empresa\"}" })
        {
            var rejected = await ExecuteAsync(body, typeof(PutCompanyRequest), options);
            Assert.False(rejected.Called); Assert.IsType<BadRequestObjectResult>(rejected.Context.Result);
        }
        var insensitive = await ExecuteAsync("{\"NAME\":\"Empresa\"}", typeof(PutCompanyRequest));
        Assert.True(insensitive.Called);
    }

    private static async Task<(ResourceExecutingContext Context, bool Called)> ExecuteAsync(string json, Type requestType, JsonOptions? options = null)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var descriptor = new ActionDescriptor { Parameters = [new ParameterDescriptor { Name = "request", ParameterType = requestType }] };
        var action = new ActionContext(http, new RouteData(), descriptor, new ModelStateDictionary());
        var context = new ResourceExecutingContext(action, [], []);
        var called = false;
        var filter = new PutRequestInputResourceFilter(Options.Create(options ?? new JsonOptions()));
        await filter.OnResourceExecutionAsync(context, () =>
        {
            called = true;
            return Task.FromResult(new ResourceExecutedContext(action, []));
        });
        return (context, called);
    }
}

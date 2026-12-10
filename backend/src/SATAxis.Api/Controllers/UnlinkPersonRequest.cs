using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UnlinkPersonRequest : PutRequest { }

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

public sealed record SimpleCommentRequest(
    string? Comment
);

using System.Text.Json;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessImpactSnapshotJsonReaderTests
{
    [Fact]
    public void ReadSnapshotString_UsesCaseInsensitivePropertyNameAndFallback()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "CoDe": "ROL-01",
              "Number": 10
            }
            """
        );

        var element = document.RootElement;

        Assert.Equal(
            "ROL-01",
            AccessImpactSnapshotJsonReader.ReadSnapshotString(
                element,
                "code",
                "fallback"
            )
        );
        Assert.Equal(
            "fallback",
            AccessImpactSnapshotJsonReader.ReadSnapshotString(
                element,
                "number",
                "fallback"
            )
        );
    }

    [Theory]
    [InlineData("{ \"Id\": 42 }", 42L)]
    [InlineData("{ \"Id\": \"43\" }", 43)]
    [InlineData("{ \"Id\": \"invalid\" }", 7)]
    [InlineData("{}", 7)]
    public void ReadSnapshotLong_SupportsNumberStringAndFallback(
        string json,
        long expected
    )
    {
        using var document = JsonDocument.Parse(json);

        var result = AccessImpactSnapshotJsonReader.ReadSnapshotLong(
            document.RootElement,
            "Id",
            7
        );

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("{ \"Id\": 42 }", 42L)]
    [InlineData("{ \"Id\": 0 }", null)]
    [InlineData("{ \"Id\": -1 }", null)]
    [InlineData("{ \"Id\": null }", null)]
    [InlineData("{}", null)]
    public void ReadSnapshotNullableLong_ReturnsOnlyPositiveIdentifiers(
        string json,
        long? expected
    )
    {
        using var document = JsonDocument.Parse(json);

        var result = AccessImpactSnapshotJsonReader.ReadSnapshotNullableLong(
            document.RootElement,
            "Id"
        );

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ReadSnapshotDate_PreservesExactInstantAndRejectsInvalidValue()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "ValidFrom": "2026-09-03T15:30:27-03:00",
              "ValidTo": "invalid"
            }
            """
        );

        Assert.Equal(
            new DateTimeOffset(2026, 9, 3, 18, 30, 27, TimeSpan.Zero),
            AccessImpactSnapshotJsonReader.ReadSnapshotDate(
                document.RootElement,
                "ValidFrom"
            )
        );
        Assert.Null(
            AccessImpactSnapshotJsonReader.ReadSnapshotDate(
                document.RootElement,
                "ValidTo"
            )
        );
    }

    [Theory]
    [InlineData("{ \"Enabled\": true }", true)]
    [InlineData("{ \"Enabled\": false }", false)]
    [InlineData("{ \"Enabled\": \"true\" }", true)]
    [InlineData("{ \"Enabled\": \"invalid\" }", false)]
    [InlineData("{}", false)]
    public void ReadSnapshotBoolean_SupportsBooleanStringAndFallback(
        string json,
        bool expected
    )
    {
        using var document = JsonDocument.Parse(json);

        var result = AccessImpactSnapshotJsonReader.ReadSnapshotBoolean(
            document.RootElement,
            "Enabled",
            false
        );

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ReadSnapshotIds_NormalizesArrayAndCommaSeparatedValues()
    {
        using var arrayDocument = JsonDocument.Parse(
            """
            {
              "Ids": [3, 1, 3, 0, -1, "2"]
            }
            """
        );
        using var stringDocument = JsonDocument.Parse(
            """
            {
              "Ids": "3, 1, 3, 0, invalid, 2"
            }
            """
        );

        Assert.Equal(
            new long[]
            {
                1,
                3
            },
            AccessImpactSnapshotJsonReader.ReadSnapshotIds(
                arrayDocument.RootElement,
                "Ids"
            )
        );
        Assert.Equal(
            new long[]
            {
                1,
                2,
                3
            },
            AccessImpactSnapshotJsonReader.ReadSnapshotIds(
                stringDocument.RootElement,
                "Ids"
            )
        );
    }

    [Fact]
    public void ReadSnapshotPublicIds_NormalizesDirectAndObjectIdentifiers()
    {
        var firstId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var secondId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        using var document = JsonDocument.Parse(
            $$"""
            {
              "Ids": [
                "{{secondId}}",
                { "id": "{{firstId}}" },
                "{{secondId}}",
                { "Id": "invalid" },
                7
              ]
            }
            """
        );

        Assert.Equal(
            new Guid[]
            {
                firstId,
                secondId
            },
            AccessImpactSnapshotJsonReader.ReadSnapshotPublicIds(
                document.RootElement,
                "Ids"
            )
        );
    }
}

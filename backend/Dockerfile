FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY SATAxis.sln ./
COPY src/SATAxis.Domain/SATAxis.Domain.csproj src/SATAxis.Domain/
COPY src/SATAxis.Application/SATAxis.Application.csproj src/SATAxis.Application/
COPY src/SATAxis.Infrastructure/SATAxis.Infrastructure.csproj src/SATAxis.Infrastructure/
COPY src/SATAxis.Api/SATAxis.Api.csproj src/SATAxis.Api/
RUN dotnet restore src/SATAxis.Api/SATAxis.Api.csproj
COPY . .
RUN dotnet publish src/SATAxis.Api/SATAxis.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends unixodbc libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 5000
ENTRYPOINT ["dotnet", "SATAxis.Api.dll"]

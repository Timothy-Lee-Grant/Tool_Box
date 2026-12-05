# THROWAWAY (issue #163): proves the rendering libraries load in the SAME runtime base as the real Dockerfile,
# as the same non-root user. Built from a temp context holding only the Runner project (never the repo Dockerfile).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props ./
COPY ToolBox.Spike.RenderLib.Runner/ ToolBox.Spike.RenderLib.Runner/
RUN dotnet publish ToolBox.Spike.RenderLib.Runner/ToolBox.Spike.RenderLib.Runner.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# No apt-get here on purpose: the point is to learn whether any extra package is needed.
RUN mkdir /out && chown $APP_UID /out
USER $APP_UID
ENTRYPOINT ["dotnet", "ToolBox.Spike.RenderLib.Runner.dll", "/out", "docker-"]

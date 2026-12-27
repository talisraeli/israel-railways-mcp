# Build a native executable (Native AOT). The -aot SDK image adds the C toolchain it links with.
FROM mcr.microsoft.com/dotnet/sdk:11.0-aot AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/IsraelRailMcp.csproj src/
RUN dotnet restore src/IsraelRailMcp.csproj -p:PublishAot=true
COPY src/ src/
RUN dotnet publish src/IsraelRailMcp.csproj -c Release -o /app --no-restore -p:PublishAot=true -p:CopyOutputSymbolsToPublishDirectory=false

# Run. The executable holds the .NET runtime, so the image only needs the libraries .NET depends on.
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["./IsraelRailMcp"]

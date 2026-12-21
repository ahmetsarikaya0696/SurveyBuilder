FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY dotnet/Survey.Core/Survey.Core.csproj dotnet/Survey.Core/
COPY dotnet/Survey.RuleWorker/Survey.RuleWorker.csproj dotnet/Survey.RuleWorker/
RUN dotnet restore dotnet/Survey.RuleWorker
COPY dotnet/Survey.Core dotnet/Survey.Core
COPY dotnet/Survey.RuleWorker dotnet/Survey.RuleWorker
RUN dotnet publish dotnet/Survey.RuleWorker -c Release -o /out

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /worker
COPY --from=build /out/ ./
ENV DOTNET_EnableDiagnostics=0
USER app
ENTRYPOINT ["dotnet", "/worker/Survey.RuleWorker.dll"]

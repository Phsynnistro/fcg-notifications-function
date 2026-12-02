# syntax=docker/dockerfile:1
# Imagem da função: build com o SDK .NET 10 → runtime = imagem oficial do Azure Functions Host (isolated, .NET 10).
# A MESMA imagem roda no Kubernetes (KEDA), no Azure Container Apps ou num Function App Premium/Flex.
ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG FUNCTIONS_IMAGE=mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0

FROM ${SDK_IMAGE} AS build
WORKDIR /src
# Restore em camada própria: só refaz quando csproj/props mudam (cache do Docker).
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Fcg.Notifications.Function/Fcg.Notifications.Function.csproj src/Fcg.Notifications.Function/
COPY tests/Fcg.Notifications.Function.UnitTests/Fcg.Notifications.Function.UnitTests.csproj tests/Fcg.Notifications.Function.UnitTests/
RUN dotnet restore src/Fcg.Notifications.Function/Fcg.Notifications.Function.csproj \
 && dotnet restore tests/Fcg.Notifications.Function.UnitTests/Fcg.Notifications.Function.UnitTests.csproj
COPY src/ src/
COPY tests/ tests/
RUN dotnet publish src/Fcg.Notifications.Function -c Release -o /home/site/wwwroot

# Estágio opcional: docker build --target test .
FROM build AS test
RUN dotnet test tests/Fcg.Notifications.Function.UnitTests -c Release

FROM ${FUNCTIONS_IMAGE} AS final
# Porta 8080 + usuário não-root "app" (uid 1654, já existe na imagem base): a imagem padrão roda como root
# na porta 80. Testado: o host sobe e consome normalmente assim.
ENV AzureWebJobsScriptRoot=/home/site/wwwroot \
    AzureFunctionsJobHost__Logging__Console__IsEnabled=true \
    FUNCTIONS_WORKER_RUNTIME=dotnet-isolated \
    ASPNETCORE_URLS=http://+:8080
COPY --from=build --chown=1654:1654 /home/site/wwwroot /home/site/wwwroot
USER 1654
EXPOSE 8080

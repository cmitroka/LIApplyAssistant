# Build from repo root:
#   docker build -f CjmApplyApi/Dockerfile -t cjm-apply-api .
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY CjmApply.Core/CjmApply.Core.csproj CjmApply.Core/
COPY CjmApplyApi/CjmApplyApi.csproj CjmApplyApi/
RUN dotnet restore CjmApplyApi/CjmApplyApi.csproj

COPY CjmApply.Core/ CjmApply.Core/
COPY CjmApplyApi/ CjmApplyApi/
RUN dotnet publish CjmApplyApi/CjmApplyApi.csproj -c Release -o /app --no-restore

FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
# Empty apiBaseUrl = same origin as this container (ACI serves SPA + API together).
RUN npm run build -- --configuration=production

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Port 80 so external bots/clients can reach the ACI FQDN without a nonstandard port.
# Default aspnet image user cannot bind <1024.
USER root
ENV ASPNETCORE_URLS=http://+:80
ENV CJM_APPLY_DB=/mnt/apply/cjm-apply.db
EXPOSE 80

COPY --from=build /app .
COPY --from=web /web/dist/jobgrid/browser ./wwwroot
ENTRYPOINT ["dotnet", "CjmApplyApi.dll"]

# Host ve gateway imajları için ortak Dockerfile. Bağlam: repo kökü (docker-compose.yml ayarlar).
#   PROJECT: csproj yolu (repo köküne göreli). Çalışacak dll compose'taki command ile verilir.
# ENTRYPOINT kabuk kullanmaz: adında tire/nokta olan ortam değişkenleri de uygulamaya olduğu gibi ulaşır.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY . .
RUN dotnet publish "$PROJECT" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet"]

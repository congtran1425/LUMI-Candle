FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG REVISION
LABEL org.opencontainers.image.title="LUMI Candle" \
      org.opencontainers.image.revision="${REVISION}"

WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys /app/App_Data/product-images \
    && chown -R app:app /home/app/.aspnet /app/App_Data/product-images \
    && chmod 700 /home/app/.aspnet/DataProtection-Keys /app/App_Data/product-images
COPY --chmod=u=rwX,go=rX web/ ./
RUN chmod -R a+rX /app/wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "LUMI Candle.dll"]

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY FitnessClub.Persistence/ FitnessClub.Persistence/
COPY FitnessClub.Contracts/ FitnessClub.Contracts/
COPY FitnessClub.CustomerModule/ FitnessClub.CustomerModule/
COPY FitnessClub.MembershipModule/ FitnessClub.MembershipModule/
COPY FitnessClub.VisitModule/ FitnessClub.VisitModule/
COPY FitnessClub.WorkoutModule/ FitnessClub.WorkoutModule/
COPY FitnessClub.Api/ FitnessClub.Api/
RUN dotnet publish FitnessClub.Api/FitnessClub.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080 8443
ENTRYPOINT ["dotnet", "FitnessClub.Api.dll"]

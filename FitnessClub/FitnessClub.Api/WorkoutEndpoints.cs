using FitnessClub.Contracts;
using FitnessClub.WorkoutModule;

namespace FitnessClub.Api;

internal static class WorkoutEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var workouts = api.MapGroup("/workouts");

        workouts.MapGet("/", (WorkoutService s, Guid? customerId) => s.Search(customerId));

        workouts.MapGet("/{id:guid}", (WorkoutService s, Guid id) =>
            s.GetById(id) is { } w ? Results.Ok(w) : Results.NotFound());

        workouts.MapPost("/", (WorkoutService s, WorkoutRequest r) =>
        {
            var workout = s.Create(r);
            return Results.Created($"/api/workouts/{workout.Id}", workout);
        });

        workouts.MapPut("/{id:guid}", (WorkoutService s, Guid id, WorkoutRequest r) =>
            s.Update(id, r) is { } w ? Results.Ok(w) : Results.NotFound());

        workouts.MapPost("/{id:guid}/complete", (WorkoutService s, Guid id, long? version) =>
            s.Complete(id, version) ? Results.NoContent() : Results.NotFound());

        workouts.MapPost("/{id:guid}/cancel", (WorkoutService s, Guid id, long? version) =>
            s.Cancel(id, version) ? Results.NoContent() : Results.NotFound());
    }
}

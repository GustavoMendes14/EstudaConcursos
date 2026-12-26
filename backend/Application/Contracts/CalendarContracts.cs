namespace EstudaConcursos.Application;

public sealed record CalendarEvent(Guid Id, string Title, string Kind, DateOnly? StartsOn, DateOnly? EndsOn,
    string Notes, string Source, int? Page, string Evidence);
public sealed record CalendarState(int Revision = 0, DateTimeOffset? ExtractedAt = null, CalendarEvent[]? Events = null,
    int Rejected = 0);
public sealed record CalendarContestResponse(Guid Id, string Title, string Role, string Board,
    int Revision, DateTimeOffset? ExtractedAt, CalendarEvent[] Events, int Rejected);
public sealed record CalendarEventInput(Guid Id, string Title, string Kind, DateOnly? StartsOn, DateOnly? EndsOn, string Notes = "");
public sealed record CalendarUpdateInput(int Revision, CalendarEventInput[] Events);
public sealed record ExtractedCalendarEvent(string Title, string Kind, string StartsOn, string EndsOn, string Notes, int Page, string Evidence);
public sealed record ExtractedCalendar(ExtractedCalendarEvent[] Dates);

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class ExecutionQueueTraceOrdering
{
    // La base instalada puede usar una colación sensible a acentos. El orden visible no.
    private const string SpanishCollation = "Modern_Spanish_100_CI_AI";

    internal static IQueryable<AccessRemediationTask> Tasks(IQueryable<AccessRemediationTask> query,
        IQueryable<Person> people, string? field, bool descending) => field switch
    {
        "personreference" => TasksByPerson(query, people, descending),
        "label" => Text(query, task => task.TaskNumber, task => task.Id, descending),
        "type" => Text(query, TaskType(), task => task.Id, descending),
        "status" => Text(query, Mapped<AccessRemediationTask>(task => task.IsDeleted ? "Deleted" : task.Status,
            TaskStatuses), task => task.Id, descending),
        _ => query.OrderBy(task => task.Id), // La relación de todas las tareas tiene el mismo texto.
    };

    internal static IQueryable<ExecutionQueueItem> Queue(IQueryable<ExecutionQueueItem> query,
        IQueryable<Person> people, string kind, long? relatedId, string? field, bool descending) => field switch
    {
        "personreference" => QueueByPerson(query, people, descending),
        "label" or "type" => Text(query, Mapped<ExecutionQueueItem>(item => item.JobType,
            ExecutionQueueJobTypeOrdering.LabelMap, "Tipo de trabajo no reconocido ("), item => item.Id, descending),
        "status" => Text(query, Mapped<ExecutionQueueItem>(item => item.Status, QueueStatuses,
            "Estado no reconocido ("), item => item.Id, descending),
        "relationship" => kind == "job"
            ? descending
                ? query.OrderByDescending(item => item.ParentExecutionQueueItemId == relatedId).ThenBy(item => item.Id)
                : query.OrderBy(item => item.ParentExecutionQueueItemId == relatedId).ThenBy(item => item.Id)
            : descending
                ? query.OrderByDescending(item => item.Id == relatedId).ThenBy(item => item.Id)
                : query.OrderBy(item => item.Id == relatedId).ThenBy(item => item.Id),
        _ => query.OrderBy(item => item.Id),
    };

    private static IQueryable<AccessRemediationTask> TasksByPerson(IQueryable<AccessRemediationTask> query,
        IQueryable<Person> people, bool descending)
    {
        var rows = from task in query
            join person in people on task.PersonId equals (long?)person.Id into personGroup
            from person in personGroup.DefaultIfEmpty()
            select new
            {
                Task = task,
                DisplayName = person == null ? null :
                    (person.FirstName == null || person.FirstName.Trim() == "" ? "" : person.FirstName)
                    + (person.FirstName == null || person.FirstName.Trim() == ""
                        || person.LastName == null || person.LastName.Trim() == "" ? "" : " ")
                    + (person.LastName == null || person.LastName.Trim() == "" ? "" : person.LastName),
                Secondary = person == null || person.EmployeeNumber == null || person.EmployeeNumber.Trim() == ""
                    ? "" : "Legajo " + person.EmployeeNumber
            };
        return Text(rows, row => row.DisplayName, row => row.Secondary, row => row.Task.Id, descending)
            .Select(row => row.Task);
    }

    private static IQueryable<ExecutionQueueItem> QueueByPerson(IQueryable<ExecutionQueueItem> query,
        IQueryable<Person> people, bool descending)
    {
        var rows = from item in query
            join person in people on item.EntityId equals (long?)person.Id into personGroup
            from person in personGroup.DefaultIfEmpty()
            select new
            {
                Item = item,
                DisplayName = item.EntityType != nameof(Person) || person == null ? null :
                    (person.FirstName == null || person.FirstName.Trim() == "" ? "" : person.FirstName)
                    + (person.FirstName == null || person.FirstName.Trim() == ""
                        || person.LastName == null || person.LastName.Trim() == "" ? "" : " ")
                    + (person.LastName == null || person.LastName.Trim() == "" ? "" : person.LastName),
                Secondary = item.EntityType != nameof(Person) || person == null
                    || person.EmployeeNumber == null || person.EmployeeNumber.Trim() == ""
                    ? "" : "Legajo " + person.EmployeeNumber
            };
        return Text(rows, row => row.DisplayName, row => row.Secondary, row => row.Item.Id, descending)
            .Select(row => row.Item);
    }

    private static IOrderedQueryable<T> Text<T>(IQueryable<T> query, Expression<Func<T, string?>> key,
        Expression<Func<T, long>> id, bool descending) => Text(query, key, null, id, descending);

    private static IOrderedQueryable<T> Text<T>(IQueryable<T> query, Expression<Func<T, string?>> key,
        Expression<Func<T, string?>>? secondary, Expression<Func<T, long>> id, bool descending)
    {
        var blank = Blank(key);
        var collated = Collated(key, blank);
        IOrderedQueryable<T> ordered = descending
            ? query.OrderBy(blank).ThenByDescending(collated)
            : query.OrderBy(blank).ThenBy(collated);
        if (secondary is not null)
        {
            var secondaryBlank = Blank(secondary);
            ordered = descending
                ? ordered.ThenBy(secondaryBlank).ThenByDescending(Collated(secondary, secondaryBlank))
                : ordered.ThenBy(secondaryBlank).ThenBy(Collated(secondary, secondaryBlank));
        }
        return ordered.ThenBy(id);
    }

    private static Expression<Func<T, bool>> Blank<T>(Expression<Func<T, string?>> key)
    {
        var value = key.Body;
        var trim = Expression.Call(value, typeof(string).GetMethod(nameof(string.Trim), Type.EmptyTypes)!);
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(
            Expression.Equal(value, Expression.Constant(null, typeof(string))),
            Expression.Equal(trim, Expression.Constant(""))), key.Parameters);
    }

    private static Expression<Func<T, string>> Collated<T>(Expression<Func<T, string?>> key,
        Expression<Func<T, bool>> blank)
    {
        Expression<Func<string, string>> template = value => EF.Functions.Collate(value, SpanishCollation);
        var normalized = Expression.Condition(blank.Body, Expression.Constant(""), key.Body);
        var body = new ReplaceParameter(template.Parameters[0], normalized).Visit(template.Body)!;
        return Expression.Lambda<Func<T, string>>(body, key.Parameters);
    }

    private static Expression<Func<T, string?>> Mapped<T>(Expression<Func<T, string>> property,
        IReadOnlyDictionary<string, string> labels, string? unknownPrefix = null)
    {
        var value = property.Body;
        Expression displayed = unknownPrefix is null ? value : Expression.Call(
            typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!,
            Expression.Constant(unknownPrefix), value, Expression.Constant(")"));
        Expression<Func<string, string>> exactTemplate = text => EF.Functions.Collate(text, "Latin1_General_100_BIN2");
        var exactValue = new ReplaceParameter(exactTemplate.Parameters[0], value).Visit(exactTemplate.Body)!;
        foreach (var pair in labels)
            displayed = Expression.Condition(Expression.Equal(exactValue, Expression.Constant(pair.Key)),
                Expression.Constant(pair.Value), displayed);
        var trim = Expression.Call(value, typeof(string).GetMethod(nameof(string.Trim), Type.EmptyTypes)!);
        displayed = Expression.Condition(Expression.OrElse(
                Expression.Equal(value, Expression.Constant(null, typeof(string))),
                Expression.Equal(trim, Expression.Constant(""))),
            Expression.Constant(null, typeof(string)), displayed);
        return Expression.Lambda<Func<T, string?>>(displayed, property.Parameters);
    }

    private static Expression<Func<AccessRemediationTask, string?>> TaskType() => task =>
        EF.Functions.Collate(task.RemediationType, "Latin1_General_100_BIN2")
            == "GovernedApplicationConnectorAccountRecipientSynchronization"
            ? "Consultar y reconciliar acceso de la Aplicación"
            : task.RemediationType.ToLower().Contains("resolveorlink") ? "Resolver identidad externa"
            : task.RemediationType.ToLower().Contains("revoke") ? "Revocar acceso técnico"
            : task.RemediationType.ToLower().Contains("grant") ? "Otorgar acceso técnico"
            : task.RemediationType.ToLower().Contains("create") ? "Crear acceso técnico"
            : task.RemediationType.ToLower().Contains("disable") ? "Desactivar acceso técnico"
            : task.RemediationType;

    private static readonly IReadOnlyDictionary<string, string> TaskStatuses = new Dictionary<string, string>
    {
        ["Created"] = "Solicitada", ["PendingApproval"] = "Pendiente de aprobación", ["Approved"] = "Aprobada",
        ["PendingExecution"] = "Pendiente de ejecución", ["Queued"] = "En cola", ["Scheduled"] = "Programada",
        ["Paused"] = "En pausa", ["Retry"] = "En reintento", ["Completed"] = "Finalizada", ["Running"] = "En ejecución",
        ["Executed"] = "Ejecutada", ["VerificationPending"] = "Pendiente de verificación", ["Verified"] = "Verificada",
        ["Closed"] = "Cerrada", ["Failed"] = "Fallida", ["Cancelled"] = "Cancelada", ["Rejected"] = "Rechazada",
        ["Deleted"] = "Eliminada"
    };

    private static readonly IReadOnlyDictionary<string, string> QueueStatuses = new Dictionary<string, string>
    {
        ["Queued"] = "En cola", ["Scheduled"] = "Programado", ["Running"] = "Ejecutando", ["Paused"] = "Pausado",
        ["Retry"] = "Reintento", ["Completed"] = "Finalizado", ["Failed"] = "Error", ["Cancelled"] = "Cancelado",
        ["Rejected"] = "Rechazado", ["Created"] = "Solicitado", ["PendingApproval"] = "Pendiente de aprobación",
        ["Approved"] = "Aprobado", ["PendingExecution"] = "Pendiente de ejecución",
        ["PendingResolution"] = "Pendiente de resolver identidad", ["PendingObservation"] = "Pendiente de consultar el acceso externo",
        ["VerificationPending"] = "Pendiente de verificación", ["Verified"] = "Verificado", ["Executed"] = "Ejecutado",
        ["Closed"] = "Cerrado", ["Deleted"] = "Eliminado", ["Requested"] = "Solicitado",
        ["Acknowledged"] = "Confirmado", ["Pending"] = "Pendiente", ["Online"] = "En línea",
        ["Offline"] = "Fuera de línea", ["Idle"] = "Disponible"
    };

    private sealed class ReplaceParameter(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}

using System.Reflection;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AuditNativeExportSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ScalarExportsMatchCanonicalActorsValuesAndOrderingWithLargeUnusedPayloads()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber="AUD-NATIVE",FirstName="Ana",LastName="Pérez" };
        var timeZone = new SystemParameter { Key=SystemTimeZoneParameter.Key,Value="UTC" };
        db.AddRange(person,timeZone); await db.SaveChangesAsync();
        var user = new SysUser { Username="actual",Email="actual@audit.example.test",PersonId=person.Id };
        db.Add(user); await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026,11,1,1,15,0,TimeSpan.Zero);
        string[] results=["Success","Success ","success","Completed","Failed","FaIlEd"," "];
        string[] actions=["LoginSuccess","LoginSuccess ","loginSuccess","LoginFailed","ReportGenerated"," "];
        var unusedPayload=JsonSerializer.Serialize(new { texto=new string('x',40_000) });
        for(var i=0;i<521;i++)
            db.Add(new AuditLog { Timestamp=instant.AddSeconds(i/2),Action=actions[i%actions.Length],
                Username=i%7==0 ? "actual " : i%3==0 ? "\tanterior \r" : i%3==1 ? "" : "actual",
                SysUserPublicId=i%4==0 ? null : user.PublicId,
                EventCode=$"NAT-{i:D4}",Source="Exportación nativa",Module=i%2==0 ? "Seguridad" : " ",
                Result=results[i%results.Length],Category="Login",Message=i%4==0 ? " \t" : $"Mensaje {i}",
                Justification=i%5==0 ? "Motivo histórico" : " ",ErrorCode=i%7==0 ? "E-AUD" : "",
                IpAddress="127.0.0.1",CorrelationId=$"corr-{i:D4}",OldValuesJson=unusedPayload });
        db.Add(new AuditLog { Timestamp=instant,Action="LoginSuccess",Source="Fuera",EventCode="FUERA" });
        string[] sourceCases=["","\t","—"," Árbol ","prefijoÁRBOLsufijo","otra"];
        for(var i=0;i<sourceCases.Length;i++)
            db.Add(new AuditLog { Timestamp=instant,Action="LoginSuccess",Category="Login",Source=sourceCases[i],EventCode=$"SRC-{i}" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var root=Path.Combine(Path.GetTempPath(),"sataxis-audit-native",Guid.NewGuid().ToString("N"));
        try
        {
            var store=new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string,string?> { ["SATAxis:ReportExports:Path"]=root }).Build());
            var presenter=new ReportValuePresenter();
            const string columns="fecha,usuario,accion,resultado,categoria,modulo,motivo,mensaje,detalle_error,ip,codigo,correlacion_tecnica,fuente";
            var keys=columns.Split(',');
            foreach(var code in new[] { "AUD_ACTIVITY","AUD_LOGIN" })
            {
                var zoneId=code=="AUD_ACTIVITY" ? "UTC" : "America/Argentina/Buenos_Aires";
                var zone=TimeZoneInfo.FindSystemTimeZoneById(zoneId);
                var configuredZone=await db.SystemParameters.SingleAsync(x=>x.Key==SystemTimeZoneParameter.Key);
                configuredZone.Value=zoneId; await db.SaveChangesAsync();
                var service=new ReportService(db,artifactStore:store);
                var filters=new Dictionary<string,string> { ["field_fuente"]="Exportación nativa",["selectedColumns"]=columns,
                    ["sortBy"]="codigo",["sortDir"]=code=="AUD_ACTIVITY" ? "asc" : "desc" };
                var query=await service.QueryAsync(new(code,FiltersJson:JsonSerializer.Serialize(filters),PageSize:3));
                Assert.Equal(521,query.Total);
                var builder=typeof(ReportService).GetMethod("BuildAuditRowsAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var canonical=await (Task<List<Dictionary<string,string>>>)builder.Invoke(service,
                    [code,filters,null,null,int.MaxValue,CancellationToken.None,null,false])!;
                Assert.Equal(canonical.Select(row=>row["usuario"]).Where(x=>x!="—")
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(CultureInfo.InvariantCulture),query.Kpis["Usuarios"]);
                var expected=canonical.Select(row=>presenter.PresentRow(code,row,keys,zone))
                    .Select(row=>keys.Select(key=>row[key]).ToArray()).ToArray();
                Assert.Equal(521,expected.Length);
                foreach(var format in new[] { "CSV","EXCEL" })
                {
                    var generated=await service.GenerateAsync(new(code,format,FiltersJson:JsonSerializer.Serialize(filters)));
                    var run=await db.ReportRuns.AsNoTracking().SingleAsync(x=>x.PublicId==generated.Id);
                    Assert.True(generated.Status=="Completed",run.Error);
                    if(format=="CSV")
                    {
                        await using var file=await store.OpenReadAsync(run.Content);
                        using var parser=new Microsoft.VisualBasic.FileIO.TextFieldParser(file!,System.Text.Encoding.UTF8)
                            { HasFieldsEnclosedInQuotes=true,TrimWhiteSpace=false };
                        parser.SetDelimiters(";"); Assert.Equal(keys.Length,parser.ReadFields()!.Length);
                        var rows=new List<string[]>(); while(!parser.EndOfData) rows.Add(parser.ReadFields()!);
                        Assert.Equal(expected.SelectMany(x=>x),rows.SelectMany(x=>x));
                    }
                    else
                    {
                        var preview=await new ReportWorkbookPreviewService(store).ReadAsync(run,1,1,100);
                        Assert.Equal(522,preview.Total);
                        // Excel conserva fechas nativas. La vista del libro las
                        // convierte con cultura invariante, sin el offset textual.
                        var excelExpected=expected.Take(99).Select(row=>row.Select((value,index)=>index==0
                            ? DateTimeOffset.ParseExact(value,"yyyy-MM-dd HH:mm:ss zzz",CultureInfo.InvariantCulture)
                                .DateTime.ToString(CultureInfo.InvariantCulture)
                            : value));
                        Assert.Equal(excelExpected.SelectMany(x=>x),preview.Rows.Skip(1).SelectMany(x=>x));
                    }
                }
                var emptyFilters=JsonSerializer.Serialize(new { selectedColumns=columns,field_fuente="Sin coincidencias" });
                var empty=await service.GenerateAsync(new(code,"CSV",FiltersJson:emptyFilters));
                Assert.Equal("Completed",empty.Status);
                var again=await service.QueryAsync(new(code,FiltersJson:JsonSerializer.Serialize(filters),PageSize:3));
                Assert.Equal(query.Total,again.Total); Assert.Equal(query.Kpis.OrderBy(x=>x.Key),again.Kpis.OrderBy(x=>x.Key));
                foreach(var prefix in new[] { "field_","column_" })
                {
                    var sourceFilters=new Dictionary<string,string> { ["selectedColumns"]="codigo,fuente",[prefix+"fuente"]="árbol" };
                    var matches=await service.QueryAsync(new(code,FiltersJson:JsonSerializer.Serialize(sourceFilters),PageSize:100));
                    Assert.Equal(2,matches.Total);
                    sourceFilters[prefix+"fuente"]="arbol";
                    Assert.Equal(0,(await service.QueryAsync(new(code,FiltersJson:JsonSerializer.Serialize(sourceFilters)))).Total);
                    sourceFilters[prefix+"fuente"]="—";
                    var blanks=await service.QueryAsync(new(code,FiltersJson:JsonSerializer.Serialize(sourceFilters),PageSize:100));
                    Assert.Equal(3,blanks.Total); Assert.All(blanks.Items,row=>Assert.Equal("—",row["fuente"]));
                }
            }
        }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
}

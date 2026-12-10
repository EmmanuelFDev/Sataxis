using System.Data;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PreparePersonAccessRowsAsync(PersonReadScope scope,CertificationPersonReadQuery query,CancellationToken ct)
    {
        await using(var create=PersonQueryCommand($"""
            CREATE TABLE {scope.Tables.Rows}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL,
                SearchValues nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,FilterGroup int NOT NULL,
                MissingA bit NOT NULL,OrderA varbinary(max) NOT NULL,MissingB bit NOT NULL,OrderB varbinary(max) NOT NULL,
                TieKey varbinary(max) NOT NULL,DefaultRank int NOT NULL,DefaultName varbinary(max) NOT NULL,DefaultAccount varbinary(max) NOT NULL);
            """)) await create.ExecuteNonQueryAsync(ct);
        using var output=new DataTable();output.Columns.Add("Id",typeof(long));output.Columns.Add("Ordinal",typeof(long));
        output.Columns.Add("SearchValues",typeof(string));output.Columns.Add("FilterGroup",typeof(int));
        output.Columns.Add("MissingA",typeof(bool));output.Columns.Add("OrderA",typeof(byte[]));
        output.Columns.Add("MissingB",typeof(bool));output.Columns.Add("OrderB",typeof(byte[]));
        output.Columns.Add("TieKey",typeof(byte[]));output.Columns.Add("DefaultRank",typeof(int));
        output.Columns.Add("DefaultName",typeof(byte[]));output.Columns.Add("DefaultAccount",typeof(byte[]));
        long cursor=0;var size=64;
        while(true)
        {
            output.Clear();using var budget=ReportReadBudget.Begin();
            try
            {
                var keys=new List<(long Id,long Ordinal)>(size);
                await using(var command=PersonQueryCommand($"""
                    SELECT TOP(@size) k.Id,k.Ordinal FROM {scope.Tables.Items} k JOIN {scope.Tables.Classified} c ON c.Id=k.Id
                    WHERE c.IsAccess=1 AND k.Ordinal>@cursor ORDER BY k.Ordinal;
                    """,("@size",size),("@cursor",cursor)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) keys.Add((reader.GetInt64(0),reader.GetInt64(1)));
                if(keys.Count==0) break;
                var values=await ReadPersonAccessEvaluationsAsync(scope,keys.Select(key=>key.Id).ToArray(),true,ct);
                long bytes=0;
                foreach(var key in keys)
                {
                    var value=values[key.Id];var (a,b)=PersonAccessSortValues(value,query.SortBy);
                    var search=JsonSerializer.Serialize(new[]{value.AccessDisplayName,value.AccessCode,value.AccountName,
                        value.RecipientResolution?.BusinessApplicationName,value.ConnectorName,value.RecipientResolution?.ConnectorName}
                        .Select(text=>(text??"").ToLower(CultureInfo.GetCultureInfo("es-AR"))));
                    var orderA=OrphanTextKey(a??"",true);var orderB=OrphanTextKey(b??"",true);
                    var tie=OrphanTextKey(PersonAccessKey(scope.RunPublicId,scope.NodeKey,value),true);
                    var name=OrphanTextKey(value.AccessDisplayName,false);var account=OrphanTextKey(value.AccountName,false);
                    bytes+=search.Length*2L+orderA.Length+orderB.Length+tie.Length+name.Length+account.Length;
                    if(bytes>ReportReadBudget.RowBytes) break;
                    output.Rows.Add(key.Id,key.Ordinal,search,PersonAccessFilterGroup(value.AccessComparisonResult),
                        string.IsNullOrWhiteSpace(a),orderA,string.IsNullOrWhiteSpace(b),orderB,tie,
                        CertificationHierarchyProjection.ComparisonRank(value.AccessComparisonResult),name,account);
                }
                if(bytes>ReportReadBudget.RowBytes)
                {if(size==1) throw ReportReadBudget.Capacity();size=Math.Max(1,size/2);continue;}
                await WritePersonQueryBatchAsync(scope.Tables.Rows,output,ct);cursor=keys[^1].Ordinal;
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);}
        }
    }

    private async Task<(int Page,int Size,int Total,int Unfiltered,List<(long Id,long Ordinal)> Keys)> ReadPersonAccessKeysAsync(
        PersonReadScope scope,CertificationPersonReadQuery query,CancellationToken ct)
    {
        var search=(query.Search??"").Trim().ToLower(CultureInfo.GetCultureInfo("es-AR"));
        var group=query.ResultFilter switch{"compliant"=>1,"deviation"=>2,"not-evaluable"=>3,_=>0};
        const string predicate="(@filter=0 OR FilterGroup=@filter) AND (@search=N'' OR EXISTS(SELECT 1 FROM OPENJSON(SearchValues) s WHERE CHARINDEX(@search,s.[value] COLLATE Latin1_General_100_BIN2)>0))";
        int total,unfiltered;
        await using(var count=PersonQueryCommand($"SELECT (SELECT COUNT_BIG(*) FROM {scope.Tables.Rows}),(SELECT COUNT_BIG(*) FROM {scope.Tables.Rows} WHERE {predicate});",
            ("@filter",group),("@search",search)))
        await using(var reader=await count.ExecuteReaderAsync(ct))
        {await reader.ReadAsync(ct);unfiltered=checked((int)reader.GetInt64(0));total=checked((int)reader.GetInt64(1));}
        var size=Math.Clamp(query.PageSize,1,100);var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var direction=query.SortDir=="desc"?"DESC":"ASC";
        var source=scope.Branch is null?"Ordinal":"DefaultRank,DefaultName,DefaultAccount,Ordinal";
        var order=query.SortBy.Length==0?source:$"MissingA,OrderA {direction},MissingB,OrderB {direction},TieKey,{source}";
        var keys=new List<(long,long)>(size);
        await using(var command=PersonQueryCommand($"SELECT Id,Ordinal FROM {scope.Tables.Rows} WHERE {predicate} ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;",
            ("@filter",group),("@search",search),("@offset",(long)(page-1)*size),("@size",size)))
        await using(var reader=await command.ExecuteReaderAsync(ct))
            while(await reader.ReadAsync(ct)) keys.Add((reader.GetInt64(0),reader.GetInt64(1)));
        return(page,size,total,unfiltered,keys);
    }

    private static int PersonAccessFilterGroup(string result)=>result switch{
        "Compliant"=>1,"Missing" or "Excess" or "Forbidden" or "Orphan"=>2,
        "NotEvaluable" or "Unmapped" or "NotApplicable"=>3,_=>0};

    private static (string? A,string? B) PersonAccessSortValues(CertificationEvaluation value,string field)=>field switch
    {
        "access"=>(value.AccessDisplayName.Length==0?value.AccessCode:value.AccessDisplayName,value.AccessCode),
        "account"=>(value.AccountName,null),"explanation"=>(value.EvaluationExplanation,value.Recommendation),
        "comparison"=>(value.AccessComparisonResult switch{"Compliant"=>"Conforme","Missing"=>"Faltante","Excess"=>"Excesivo",
            "Forbidden" or "Orphan"=>"Desvío registrado","Unmapped"=>"Sin correspondencia","NotApplicable"=>"No aplicable",
            "NotEvaluable"=>"No evaluable",""=>null,_=>value.AccessComparisonResult},null),
        "coverage"=>(value.EvaluationReasonCode switch{"UnverifiedExternalIdentity"=>"Identidad no verificada",
            "AmbiguousRecipientAccount"=>"Receptor ambiguo","MissingRecipientAccount" or "MissingApplicationConnector"=>"Receptor incompleto",
            _=>value.EvidenceAvailable?"Evidencia disponible":"Evidencia incompleta"},null),
        "expected"=>(value.Expected?"1":"0",null),"observed"=>(value.Observed?"1":"0",null),_=>(null,null)
    };
}

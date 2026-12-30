# USE Analyzer

目前僅建立專案、共用時間格線及延遲直方圖；尚未實作 ETL 分析、評分或 HTML 報表。

```powershell
dotnet test QSoft.ETW.Tests\QSoft.ETW.Tests.csproj
```

完整方案包含 C++ 專案，需使用 Visual Studio MSBuild 建置。時間格線使用半開區間
`[start, end)`，對本地時間以 UTC 刻度計算經過時間；呼叫者必須提供相同時鐘基準與
`DateTimeKind`。延遲直方圖的百分位數是估計的格線上界，超過可表示的有限範圍時回傳
正無限大，呼叫者不得將其當作有限的精確延遲。

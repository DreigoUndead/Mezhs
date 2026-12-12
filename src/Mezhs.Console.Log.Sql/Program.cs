using Mezhs.Console.Log.Shared;
using Mezhs.Console.Log.Sql;

var shared = new LogShared();
return new Commands(new LogSql(shared), shared).Run();

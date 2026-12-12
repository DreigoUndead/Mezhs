using Mezhs.Console.Log.Data;
using Mezhs.Console.Log.Shared;

var shared = new LogShared();
return new Commands(new LogData(shared), shared).Run();

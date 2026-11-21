using LiveMaker.Player;
using System.Text;

// A WinExe may be launched from an IDE/pipe with a non-UTF-8 legacy code page.
try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { /* No terminal attached. */ }
return PlayerEntry.Run(args);

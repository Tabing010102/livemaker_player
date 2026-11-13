using System.Text;
using LiveMaker.Player;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
return args.Contains("--demo", StringComparer.Ordinal) ? DemoApplication.Run(args) : GameApplication.Run(args);

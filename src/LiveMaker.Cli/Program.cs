using System.Text;
using LiveMaker.Cli;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
return CliApplication.Run(args, Console.Out, Console.Error);

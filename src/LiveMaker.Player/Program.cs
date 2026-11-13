using System.Text;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.WriteLine("LiveMaker Player: the interactive player is planned for Phase 2.");

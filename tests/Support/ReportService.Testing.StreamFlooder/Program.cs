using System.Globalization;

// A deterministic child that writes a requested volume to standard error first and
// then to standard output, then exits with a requested code. Writing standard error
// first, without draining standard output, is what deadlocks a reader that drains
// standard output to completion before it starts reading standard error: once the
// standard-error pipe buffer fills, this child blocks on the write while that reader
// stays blocked on standard output this child has not produced yet.
// The --stderr-hex/--stdout-hex options write exact bytes (for example E296A0, the
// UTF-8 black square) instead of the filler for that stream, so a test can prove
// how the reader decodes a non-ASCII child.

var stdErrBytes = 0;
var stdOutBytes = 0;
var exitCode = 0;
string? stdErrHex = null;
string? stdOutHex = null;

for (var i = 0; i < args.Length - 1; i++)
{
    switch (args[i])
    {
        case "--stderr-bytes":
            stdErrBytes = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--stdout-bytes":
            stdOutBytes = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--stderr-hex":
            stdErrHex = args[i + 1];
            break;
        case "--stdout-hex":
            stdOutHex = args[i + 1];
            break;
        case "--exit-code":
            exitCode = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        default:
            break;
    }
}

WriteStandardStream(Console.OpenStandardError(), stdErrHex, (byte)'E', stdErrBytes);
WriteStandardStream(Console.OpenStandardOutput(), stdOutHex, (byte)'O', stdOutBytes);
return exitCode;

static void WriteStandardStream(Stream stream, string? hex, byte fill, int count)
{
    using (stream)
    {
        if (hex is not null)
        {
            stream.Write(Convert.FromHexString(hex));
        }
        else
        {
            var buffer = new byte[Math.Min(64 * 1024, Math.Max(count, 1))];
            Array.Fill(buffer, fill);

            var remaining = count;
            while (remaining > 0)
            {
                var take = Math.Min(remaining, buffer.Length);
                stream.Write(buffer.AsSpan(0, take));
                remaining -= take;
            }
        }

        stream.Flush();
    }
}

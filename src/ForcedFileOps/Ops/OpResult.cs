namespace ForcedFileOps
{
    internal sealed class OpResult
    {
        public int ExitCode;
        public string Message;

        public bool Ok
        {
            get { return ExitCode == ExitCodes.Ok; }
        }

        public static OpResult Success(string message)
        {
            return new OpResult { ExitCode = ExitCodes.Ok, Message = message };
        }

        public static OpResult Fail(int exitCode, string message)
        {
            return new OpResult { ExitCode = exitCode, Message = message };
        }
    }
}

namespace ForcedFileOps
{
    internal static class ExitCodes
    {
        public const int Ok = 0;
        public const int Cancelled = 1;
        public const int BadArguments = 2;
        public const int StillLocked = 3;
        public const int Scheduled = 4;
        public const int NeedAdmin = 5;
    }
}

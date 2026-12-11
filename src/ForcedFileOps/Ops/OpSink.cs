using System;
using System.Collections.Generic;

namespace ForcedFileOps
{
    internal interface IOpSink
    {
        void Stage(string text);
        void Holders(IList<Holder> holders);
        void HolderState(int pid, HolderState state);
        void Progress(int done, int total);
        bool IsCancelled { get; }
    }

    internal sealed class NullSink : IOpSink
    {
        public void Stage(string text) { }
        public void Holders(IList<Holder> holders) { }
        public void HolderState(int pid, HolderState state) { }
        public void Progress(int done, int total) { }
        public bool IsCancelled { get { return false; } }
    }

    internal sealed class ConsoleSink : IOpSink
    {
        public void Stage(string text)
        {
            Console2.WriteLine(text);
        }

        public void Holders(IList<Holder> holders)
        {
            if (holders.Count == 0)
            {
                Console2.WriteLine("占用方: 未发现");
                return;
            }
            Console2.WriteLine("占用方: " + holders.Count);
            foreach (Holder holder in holders)
            {
                Console2.WriteLine("  " + holder.Pid + "\t" + holder.ProcessName + "\t" +
                    (holder.HeldPath ?? "") + "\t" + holder.Source);
            }
        }

        public void HolderState(int pid, HolderState state)
        {
            Console2.WriteLine("  [pid " + pid + "] " + StateText(state));
        }

        public void Progress(int done, int total)
        {
            Console2.WriteLine("进度: " + done + "/" + total);
        }

        public bool IsCancelled { get { return false; } }

        private static string StateText(HolderState state)
        {
            switch (state)
            {
                case ForcedFileOps.HolderState.CloseRequested: return "请求关闭";
                case ForcedFileOps.HolderState.Terminated: return "已结束";
                case ForcedFileOps.HolderState.Released: return "已释放";
                case ForcedFileOps.HolderState.Failed: return "无法结束";
                default: return "持有中";
            }
        }
    }
}

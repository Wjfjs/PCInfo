using System.Runtime.InteropServices;

namespace PCInfo.App
{
    // 로그인 세션마다 하나만 실행되게 한다.
    // 이미 실행 중이면 그쪽에 요청을 전달한다.
    internal sealed class SingleInstance : IDisposable
    {
        private const string Prefix = @"Local\PCInfo.";

        private readonly Mutex mutex;
        private readonly EventWaitHandle show;
        private readonly EventWaitHandle exit;
        private readonly List<RegisteredWaitHandle> waits = new();

        public SingleInstance()
        {
            // 먼저 실행된 쪽이 준비를 마치기 전에 보낸 요청도 남도록
            // 신호를 만든 뒤에 순서를 정한다
            show = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + "Show");
            exit = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + "Exit");
            mutex = new Mutex(false, Prefix + "Instance", out bool created);
            IsFirst = created;
        }

        public bool IsFirst { get; }

        // 실행 중인 프로그램에 창을 열라고 알린다
        public void RequestShow()
        {
            // 방금 사용자가 실행한 이 프로세스만 앞으로 나올 권한이 있으므로 넘겨준다
            AllowSetForegroundWindow(AnyProcess);
            show.Set();
        }

        public void RequestExit() => exit.Set();

        // 다른 실행에서 온 요청을 화면 스레드에서 처리한다
        public void Listen(SynchronizationContext ui, Action onShow, Action onExit)
        {
            Register(show, onShow);
            Register(exit, onExit);

            void Register(WaitHandle handle, Action action) =>
                waits.Add(ThreadPool.RegisterWaitForSingleObject(
                    handle, (_, _) => ui.Post(_ => action(), null),
                    null, Timeout.Infinite, executeOnlyOnce: false));
        }

        public void Dispose()
        {
            foreach (RegisteredWaitHandle wait in waits)
                wait.Unregister(null);

            mutex.Dispose();
            show.Dispose();
            exit.Dispose();
        }

        private const int AnyProcess = -1;

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);
    }
}

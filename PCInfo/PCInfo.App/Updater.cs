using System.Reflection;
using PCInfo.Core.Logging;
using Velopack;
using Velopack.Sources;

namespace PCInfo.App
{
    internal enum UpdateState
    {
        // 설치 파일로 설치하지 않아 업데이트할 수 없다 (개발 중인 빌드 등)
        NotInstalled,
        Idle,
        Checking,
        UpToDate,
        Available,
        Downloading,
        Failed
    }

    // 새 버전을 확인하고 설치한다. 화면 스레드에서만 사용한다.
    // 이 프로그램에서 인터넷에 접속하는 유일한 곳이며, 사용자가 확인을 누르거나
    // 자동 확인을 켰을 때만 접속한다.
    internal sealed class Updater
    {
        public const string ReleasesUrl = "https://github.com/Wjfjs/PCInfo/releases";

        private readonly UpdateManager manager;
        private UpdateInfo? update;

        public Updater()
        {
            string source = GetMetadata("UpdateSource");

            // 설치와 업데이트를 시험할 때는 로컬 폴더를 넣어 빌드한다 (tools/pack.ps1)
            manager = source.StartsWith("https://github.com/")
                ? new UpdateManager(new GithubSource(source, null, prerelease: false))
                : new UpdateManager(source);
            State = manager.IsInstalled ? UpdateState.Idle : UpdateState.NotInstalled;
        }

        public event Action? Changed;

        public UpdateState State { get; private set; }

        // 내려받은 정도 (0~100)
        public int Progress { get; private set; }

        public string? NewVersion => update?.TargetFullRelease.Version.ToString();

        // 커밋 해시(+ 뒤)는 빼고 보여준다
        public static string CurrentVersion { get; } =
            typeof(Updater).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion.Split('+')[0];

        public async Task CheckAsync()
        {
            if (State is UpdateState.NotInstalled or
                UpdateState.Checking or UpdateState.Downloading)
                return;

            SetState(UpdateState.Checking);

            try
            {
                update = await Task.Run(() => manager.CheckForUpdatesAsync());
                SetState(update == null ? UpdateState.UpToDate : UpdateState.Available);
            }
            // 연결 실패, 요청 제한, 잘못된 응답 등 원인이 다양하고,
            // 어떤 경우에도 본래 기능에 영향을 주면 안 된다
            catch (Exception ex)
            {
                Fail("업데이트를 확인하지 못했습니다.", ex);
            }
        }

        // 내려받고 나면 프로그램을 끝내야 설치된다. 성공하면 true.
        // 받은 파일은 배포 목록의 해시와 비교해 다르면 설치하지 않는다 (Velopack).
        public async Task<bool> DownloadAsync()
        {
            if (State != UpdateState.Available || update == null)
                return false;

            Progress = 0;
            SetState(UpdateState.Downloading);

            try
            {
                var progress = new Progress<int>(value =>
                {
                    Progress = value;
                    Changed?.Invoke();
                });

                await Task.Run(() => manager.DownloadUpdatesAsync(
                    update, ((IProgress<int>)progress).Report));
                manager.WaitExitThenApplyUpdates(update.TargetFullRelease);

                return true;
            }
            catch (Exception ex)
            {
                Fail("업데이트를 내려받지 못했습니다.", ex);
                return false;
            }
        }

        private void Fail(string message, Exception ex)
        {
            Log.Error(message, ex);
            update = null;
            SetState(UpdateState.Failed);
        }

        private void SetState(UpdateState state)
        {
            State = state;
            Changed?.Invoke();
        }

        private static string GetMetadata(string key) =>
            typeof(Updater).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .First(a => a.Key == key).Value!;
    }
}

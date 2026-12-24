using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using VaticanDefendor;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Accounts;

public static class OptimisticAccountVerification
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Presenter;
    private static Type PresenterType;

    private static object Read(string Name)
    {
        return PresenterType.GetField(Name, Fields).GetValue(Presenter);
    }

    private static Task Invoke(string Name, params object[] Arguments)
    {
        return (Task)PresenterType.GetMethod(Name).Invoke(Presenter, Arguments);
    }

    private static void Require(bool Condition, string Message)
    {
        if (!Condition)
        {
            throw new InvalidOperationException(Message);
        }
    }

    public static object CompilePlayerScripts()
    {
        Require(!Application.isPlaying, "Compile player scripts outside Play Mode.");
        string OutputDirectory = System.IO.Path.GetFullPath("Builds/OptimisticAccount/PlayerScripts");
        Require(OutputDirectory.StartsWith("M:\\Prototypes\\VaticanDefendor\\", StringComparison.OrdinalIgnoreCase),
            "Build output must stay inside the project.");
        System.IO.Directory.CreateDirectory(OutputDirectory + "/Client");
        System.IO.Directory.CreateDirectory(OutputDirectory + "/Server");
        UnityEditor.Build.Player.ScriptCompilationSettings Settings = new()
        {
            target = UnityEditor.BuildTarget.StandaloneWindows64,
            group = UnityEditor.BuildTargetGroup.Standalone,
            subtarget = (int)UnityEditor.StandaloneBuildSubtarget.Player,
            options = UnityEditor.Build.Player.ScriptCompilationOptions.DevelopmentBuild
        };
        UnityEditor.Build.Player.ScriptCompilationResult Client =
            UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(Settings, OutputDirectory + "/Client");
        Require(Client.assemblies != null && Client.assemblies.Count > 0, "Client player script compilation failed.");
        Settings.subtarget = (int)UnityEditor.StandaloneBuildSubtarget.Server;
        UnityEditor.Build.Player.ScriptCompilationResult Server =
            UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(Settings, OutputDirectory + "/Server");
        Require(Server.assemblies != null && Server.assemblies.Count > 0, "Server player script compilation failed.");
        return new { ClientAssemblies = Client.assemblies.Count, ServerAssemblies = Server.assemblies.Count };
    }

    public static async Task<object> Main()
    {
        Require(Application.isPlaying, "Run the account verification in Play Mode.");
        GameObject Root = new("OptimisticAccountVerification");
        Root.hideFlags = HideFlags.DontSave;
        BackendAccountClient Account = new("http://127.0.0.1:9278", "verification");
        bool Started = false;
        OnlineAccountView View = Root.AddComponent<OnlineAccountView>();
        View.Initialize(Account, () => Started = true, () => { });
        Presenter = typeof(OnlineAccountView).GetField("_presenter", Fields).GetValue(View);
        PresenterType = Presenter.GetType();
        try
        {
            await Invoke("LoadLobby");
            await Invoke("LoadShop");
            await Invoke("LoadCurrencyShop");
            await Invoke("LoadPrestige");
            object Catalog = Read("PrestigeCatalog");
            object Upgrade = ((Array)Catalog.GetType().GetField("upgrades").GetValue(Catalog)).GetValue(0);
            UnityEngine.UI.Button BuyButton = View.GetComponentsInChildren<UnityEngine.UI.Button>()
                .Single(Button => Button.name == "Buy prestige level");
            BuyButton.onClick.Invoke();
            CanvasGroup AccountGroup = (CanvasGroup)typeof(OnlineAccountView).GetField("_group", Fields).GetValue(View);
            Require(AccountGroup.interactable, "Prestige action blocked account navigation.");
            Catalog = Read("PrestigeCatalog");
            Upgrade = ((Array)Catalog.GetType().GetField("upgrades").GetValue(Catalog)).GetValue(0);
            Require((int)Upgrade.GetType().GetField("currentLevel").GetValue(Upgrade) == 1, "First upgrade was not projected.");
            Require(Invoke("BuyPrestige", "verification", Upgrade).IsCompleted, "Second upgrade waited for the network.");
            Require(Invoke("Buy", "spear", "verification").IsCompleted, "Weapon action waited for the network.");
            CurrencyShop Currency = (CurrencyShop)Read("_currencyShop");
            Require(Invoke("BuyCurrency", Currency.offers.Single(Item => Item.kind == "prestige")).IsCompleted, "Exchange waited.");
            Require(Invoke("BuyCurrency", Currency.offers.Single(Item => Item.kind == "energy")).IsCompleted, "Energy purchase waited.");
            Require((long)Read("WalletBalance") == 250 && (long)Read("_gemBalance") == 70, "Projected wallet is incorrect.");
            await Invoke("OpenProfile");
            WeaponInventory Weapons = (WeaponInventory)Read("_weapons");
            string PendingWeapon = Weapons.Weapons.Single(Item => Item.InstanceId.StartsWith("pending-")).InstanceId;
            PresenterType.GetMethod("ToggleWeapon").Invoke(Presenter, new object[] { PendingWeapon });
            Require(Invoke("SaveLoadout").IsCompleted, "Loadout save waited.");
            Require(((WeaponInventory)Read("_weapons")).Loadout.Contains(PendingWeapon), "Pending weapon cannot be equipped.");
            Require(Invoke("SaveProfile", "Optimistic Knight", "avatar-one").IsCompleted, "Profile save waited.");
            Require(((AccountProfile)Read("_profile")).displayName == "Optimistic Knight", "Profile was not projected.");
            PresenterType.GetMethod("StartRun").Invoke(Presenter, null);
            Require(!Started, "Run started before account synchronization.");
            PresenterType.GetMethod("ClearSession").Invoke(Presenter, null);
            UnityEngine.Object.DestroyImmediate(Root);

            Root = new GameObject("OptimisticAccountRestoredVerification");
            Root.hideFlags = HideFlags.DontSave;
            View = Root.AddComponent<OnlineAccountView>();
            View.Initialize(Account, () => Started = true, () => { });
            Presenter = typeof(OnlineAccountView).GetField("_presenter", Fields).GetValue(View);
            await Invoke("LoadLobby");
            Require(((AccountProfile)Read("_profile")).displayName == "Optimistic Knight", "Journal did not restore the pending profile.");
            DateTime Deadline = DateTime.UtcNow.AddSeconds(35);
            while ((Task)Read("OperationWorker") is Task Worker && !Worker.IsCompleted && DateTime.UtcNow < Deadline)
            {
                await Task.Delay(100);
            }
            Require(((Task)Read("OperationWorker")).IsCompleted, "Account synchronization did not finish.");
            Require((long)Read("WalletBalance") == 450 && (long)Read("_gemBalance") == 70, "Rejected upgrade did not reconcile the wallet.");
            Weapons = (WeaponInventory)Read("_weapons");
            Require(Weapons.Weapons.Length == 2 && Weapons.Loadout.Length == 2 &&
                Weapons.Loadout.All(Identity => !Identity.StartsWith("pending-")), "Granted ID did not replace the pending weapon in loadout.");
            Catalog = Read("PrestigeCatalog");
            Upgrade = ((Array)Catalog.GetType().GetField("upgrades").GetValue(Catalog)).GetValue(0);
            Require((int)Upgrade.GetType().GetField("currentLevel").GetValue(Upgrade) == 1, "Rejected upgrade did not roll back.");
            Require(((AccountProfile)Read("_profile")).avatarAssetKey == "avatar-one", "Avatar did not synchronize.");
            PresenterType.GetMethod("StartRun").Invoke(Presenter, null);
            Require(Started, "Synchronized loadout cannot start a run.");
            using HttpClient Control = new();
            string State = await Control.GetStringAsync("http://127.0.0.1:9278/__test");
            Require(State.Contains("\"posts\": 7"), "Lost response duplicated an account operation.");
            await Invoke("LoadCurrencyShop");
            Currency = (CurrencyShop)Read("_currencyShop");
            await Invoke("BuyCurrency", Currency.offers.Single(Item => Item.kind == "prestige"));
            Catalog = Read("PrestigeCatalog");
            Upgrade = ((Array)Catalog.GetType().GetField("upgrades").GetValue(Catalog)).GetValue(0);
            await Invoke("BuyPrestige", "verification", Upgrade);
            Catalog = Read("PrestigeCatalog");
            Upgrade = ((Array)Catalog.GetType().GetField("upgrades").GetValue(Catalog)).GetValue(0);
            await Invoke("BuyPrestige", "verification", Upgrade);
            await Invoke("SaveProfile", "Conflict", "avatar-one");
            Require((long)Read("WalletBalance") == 150, "Dependent purchases were not projected.");
            Deadline = DateTime.UtcNow.AddSeconds(25);
            while ((Task)Read("OperationWorker") is Task PendingWorker && !PendingWorker.IsCompleted && DateTime.UtcNow < Deadline)
            {
                await Task.Delay(100);
            }
            Require(((Task)Read("OperationWorker")).IsCompleted, "Dependent rejection did not settle.");
            Require((long)Read("WalletBalance") == 650, "Dependent rejection rolled back an independent exchange.");
            Require(((AccountProfile)Read("_profile")).displayName == "Optimistic Knight", "Conflicting profile name did not roll back.");
            State = await Control.GetStringAsync("http://127.0.0.1:9278/__test");
            Require(State.Contains("\"posts\": 10"), "Dependent level was sent after its prerequisite failed.");
            return new { Passed = true, ImmediateApplication = true, Queue = true, Rejection = true,
                LostResponse = true, Restart = true, GrantedWeaponSelection = true, StartBarrier = true,
                DependentRollback = true, ProfileConflict = true };
        }
        finally
        {
            PresenterType.GetMethod("ClearSession").Invoke(Presenter, null);
            UnityEngine.Object.DestroyImmediate(Root);
            Account.Dispose();
        }
    }
}

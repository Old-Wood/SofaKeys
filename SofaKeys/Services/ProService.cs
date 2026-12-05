using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using SofaKeys.Settings;
using Windows.Services.Store;

namespace SofaKeys.Services
{
    /// <summary>
    /// Sofa Keyboard Pro: a one-off (durable) Microsoft Store add-on that unlocks the Pro themes.
    /// The add-on's Product ID in Partner Center must be exactly <see cref="ProductId"/>.
    /// Ownership is cached in settings so Pro themes keep working offline, and re-checked with the Store at every start.
    /// </summary>
    internal static class ProService
    {
        /// <summary>The add-on's Product ID in Partner Center (the Store calls it the in-app offer token).</summary>
        public const string ProductId = "SofaKeyboardPro";

        /// <summary>Pro is owned and not hidden by test mode. Use this everywhere Pro matters.</summary>
        public static bool IsPro => _owned && !SimulateFree;
        /// <summary>Pro is really owned, even while test mode hides it (for the feedback details line).</summary>
        public static bool Owned => _owned;
        /// <summary>Test mode "Back to basic": Pro reads as not owned for this session. Never saved.</summary>
        public static bool SimulateFree { get; private set; }
        private static bool _owned;
        /// <summary>Local price from the Store, like "£2.49". Empty until the Store has answered.</summary>
        public static string Price { get; private set; } = "";
        public static event Action? Changed;

        private static AppSettings? _settings;
        private static string? _storeId;

        public static void Init(AppSettings settings)
        {
            _settings = settings;
            _owned = settings.ProUnlocked;
        }

        /// <summary>Asks the Store whether the add-on is owned and what it costs. Safe to call any time; never throws.</summary>
        public static async Task RefreshAsync()
        {
            if (_settings == null || !Native.NativeMethods.HasPackageIdentity()) return;
            try
            {
                var context = StoreContext.GetDefault();

                // Ownership: the app licence lists every add-on the user owns. Works offline from the cached licence.
                var license = await context.GetAppLicenseAsync();
                bool owned = false;
                foreach (var addOn in license.AddOnLicenses.Values)
                    if (addOn.InAppOfferToken == ProductId && addOn.IsActive) owned = true;
                SetPro(owned);

                // Price and Store ID (needs the network; fine if it fails).
                var products = await context.GetAssociatedStoreProductsAsync(new[] { "Durable" });
                if (products.ExtendedError == null)
                {
                    foreach (var product in products.Products.Values)
                    {
                        if (product.InAppOfferToken != ProductId) continue;
                        _storeId = product.StoreId;
                        Price = product.Price?.FormattedPrice ?? "";
                        if (product.IsInUserCollection) SetPro(true);
                    }
                }
                Changed?.Invoke();
            }
            catch (Exception ex)
            {
                Log.Error("ProService.RefreshAsync", ex);
            }
        }

        /// <summary>Opens the Store purchase dialog. Returns true if the user now owns Pro.</summary>
        public static async Task<bool> PurchaseAsync(Window owner)
        {
            if (SimulateFree)
            {
                // Test mode: never call the Store.
                Log.Info("Test mode: purchase button pressed while simulating free. No Store call.");
                Views.ChoiceDialog.Ask(owner, "Sofa Keyboard Pro", "Simulated. No purchase made.", ("OK", "ok", true));
                return false;
            }
            if (!Native.NativeMethods.HasPackageIdentity())
            {
                Log.Info("Pro purchase skipped: app is not running as a Store package.");
#if DEBUG
                MessageBox.Show(owner, "Buying Pro only works in the packaged app. Use the tray menu's \"Debug: toggle Pro\" to test.",
                    "Sofa Keyboard (debug)", MessageBoxButton.OK, MessageBoxImage.Information);
#endif
                return false;
            }
            try
            {
                var context = StoreContext.GetDefault();
                WinRT.Interop.InitializeWithWindow.Initialize(context, new WindowInteropHelper(owner).EnsureHandle());

                if (_storeId == null) await RefreshAsync();
                if (_owned) return true;
                if (_storeId == null)
                {
                    MessageBox.Show(owner, "The Microsoft Store couldn't be reached. Check your connection and try again.",
                        "Sofa Keyboard", MessageBoxButton.OK, MessageBoxImage.Information);
                    return false;
                }

                StorePurchaseResult result = await context.RequestPurchaseAsync(_storeId);
                Log.Info($"Pro purchase: {result.Status}" + (result.ExtendedError != null ? $" (0x{result.ExtendedError.HResult:X8})" : ""));
                if (result.Status == StorePurchaseStatus.Succeeded || result.Status == StorePurchaseStatus.AlreadyPurchased)
                {
                    SetPro(true);
                    Changed?.Invoke();
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("ProService.PurchaseAsync", ex);
            }
            return false;
        }

        /// <summary>Turns test mode's simulated free version on or off. The real licence and cache aren't touched.</summary>
        public static void SetSimulateFree(bool on)
        {
            SimulateFree = on;
            Changed?.Invoke();
        }

        private static void SetPro(bool owned)
        {
            _owned = owned;
            if (_settings != null) _settings.ProUnlocked = owned;
        }

#if DEBUG
        /// <summary>Debug builds only: pretend to own (or not own) Pro.</summary>
        public static void ToggleForTesting()
        {
            SetPro(!_owned);
            Changed?.Invoke();
        }
#endif
    }
}

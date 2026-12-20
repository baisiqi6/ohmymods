"""Source guardrails supplement (not replace) the production runtime/receipt suite."""

import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SHELL = (ROOT / "il2cpp" / "HeavyShieldShopShell.cs").read_text(encoding="utf-8")


def method_body(signature):
    start = SHELL.index(signature)
    opening = SHELL.index("{", start)
    depth = 1
    for index in range(opening + 1, len(SHELL)):
        depth += (SHELL[index] == "{") - (SHELL[index] == "}")
        if depth == 0:
            return SHELL[opening + 1:index]
    raise AssertionError(f"unclosed method: {signature}")


class ShopShellContract(unittest.TestCase):
    def test_unified_v2_shop_art(self):
        create = method_body("private static void Create(Kingdom kingdom, Transform layer)")
        self.assertIn("ShopV2Art.TryGet(ShopV2Kind.Shield, ShopV2Layout.RearCell,", create)
        self.assertIn("ShopV2Visuals.Bind(_object, renderer, ShopV2Kind.Shield)", create)
        self.assertIn("HeavyShieldArt.TryGetPaidShieldSprite(out _)", create)
        for retired in ("HeavyShieldAtlasId", "HeavyShieldShopLayers", "HeavyShieldGreekShopLayers",
                        "TrySequenceFrame", "TryGetShopLayerSprite", "TryGetGreekShopLayerSprite",
                        "GreeceBiomeIndex", "purchase_shield", "extra_seat_shield"):
            self.assertNotIn(retired, SHELL)

    def test_native_receipt_and_fixed_point_pricing(self):
        create = method_body("private static void CreatePoint(int index, float halfWidth)")
        self.assertIn("point.Payable.Price = point.Payment.Price", create)
        self.assertIn("point.Payable.Currency = point.Payment.Currency", create)
        self.assertIn("point.Payable.priceIncrease = 0", create)
        self.assertIn("add_OnTransactionStartedCallback", create)
        pay = method_body("internal static void OnPay(int index, long life, Player player)")
        self.assertIn("_completingPayable", pay)
        self.assertIn("Player.PayState.Completed", pay)
        self.assertIn("_floatingCurrency[i].CurrencyType", pay)
        self.assertIn("payment.Complete", pay)
        self.assertNotRegex(pay, r"\.(?:Price|Currency)\s*=")
        can_pay = method_body("internal static bool CanPay(int index, long life, Player player)")
        self.assertNotIn("TryReserve", can_pay)
        self.assertIn("ValidatePurchase", can_pay)
        self.assertIn("CanReservePurchase", method_body("private static bool CanStart(Point point, Player player)"))
        self.assertIn("CarrierPreflightReady", SHELL)
        for signature in ("internal static void OnPay(", "private static void Cancel(",
                          "private static void AdvanceFailedStarts(", "private static void OnTransactionStarted(",
                          "internal static void Clear("):
            with self.subTest(method=signature):
                self.assertNotIn("wallet.AddCurrency", method_body(signature))
        self.assertNotIn("Professions", SHELL)

    def test_registration_precedes_activation_and_cleanup_matches_header(self):
        create = method_body("private static void CreatePoint(int index, float halfWidth)")
        self.assertLess(create.index("ownerInterface.IsLocked"), create.index("RegisterObject"))
        self.assertLess(create.index("RegisterObject"), create.index("PointHeaderMatches(point)"))
        root_create = method_body("private static void Create(Kingdom kingdom, Transform layer)")
        self.assertLess(root_create.index("HeaderMatches()"), root_create.index("_object.SetActive(true)"))
        clear = method_body("internal static void Clear(string reason)")
        self.assertLess(clear.index("point.Payable.forceBlockPayment = true"), clear.index("DeregisterObject"))
        self.assertIn("found.Pointer == point.Header.Pointer", clear)
        self.assertIn("CancelPendingTransactions()", clear)
        self.assertIn("HasUnsettledNativeTransaction()", clear)
        disabled = method_body("internal static void OnOwnerDisabled(HeavyShieldShopShellOwner owner, int index, long life)")
        self.assertNotIn("Clear(", disabled)
        self.assertIn("IntPtr reason", SHELL)

    def test_world_and_menu_gates(self):
        self.assertIn("HeroShopRetention.Decide(in probe)", SHELL)
        for signature in ("private static bool CanStart(", "internal static void OnPay(",
                          "private static void AdvanceFailedStarts("):
            with self.subTest(method=signature):
                self.assertIn("!NetworkBigBoss.HasWorldAuth", method_body(signature))
        for gate in ("RemoteMenuOpen", "WithdrawOutsideTerritory", "InsideCurrentTerritory"):
            self.assertIn(f"private static bool {gate}(", SHELL)
        self.assertIn("kingdom.Pointer == _kingdom.Pointer && layer.Pointer == _layer.Pointer", SHELL)
        self.assertIn("Game.State.Menu", SHELL)
        self.assertIn("HeroShopPlacementNative.Find", SHELL)
        self.assertIn("HeroShopGrounding.TryResolve", SHELL)
        self.assertIn("root.IsChildOf(layer)", SHELL)

    def test_failed_started_uses_later_exact_driver_cancellation(self):
        started = method_body("private static void OnTransactionStarted(int index, long life, Player player)")
        self.assertIn("FailStarted", started)
        self.assertNotIn(".CancelTransaction(", started)
        self.assertNotIn(".DropFloatingCurrency(", started)
        failed = method_body("private static void FailStarted(Point point, Player player, long life, string reason)")
        self.assertIn("ObserveFailedStart", failed)
        self.assertIn("point.Payer = player", failed)
        self.assertNotIn(".CancelTransaction(", failed)
        advance = method_body("private static void AdvanceFailedStarts()")
        self.assertIn("Time.frameCount <= failed.StartedFrame", advance)
        self.assertIn("_shopLife != failed.ShopLife", advance)
        self.assertIn("payer.selectedPayable.Pointer.ToInt64() != failed.Payable", advance)
        self.assertIn("payer._payState != Player.PayState.Transaction", advance)
        self.assertIn("payer._payState == Player.PayState.Completed", advance)
        self.assertIn("failed.ObserveDropReturn()", advance)
        self.assertIn("failed.ObserveCleanup", advance)
        self.assertNotIn("ConfirmUnpaidCancellation", advance)


if __name__ == "__main__":
    unittest.main()

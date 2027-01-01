using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections.Generic;
using System.Linq;
using EasyHKMP.HybridCoop.Core;
using HutongGames.PlayMaker;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Exploration
{
    /// <summary>Reserves shared shop stock with the host before the local checkout can deduct Geo.</summary>
    public class ShopSyncHooks
    {
        private const string CheckoutState = "Deduct Geo and set PD";
        private const string GateState = "HybridCoop Shop Reservation";
        private const float BuyWaitSeconds = 4f;

        private readonly IHybridTransport _transport;
        private readonly ItemFlagSyncManager _itemSync;
        private readonly ShopReservationBook _hostReservations = new();
        private readonly HashSet<string> _completedPurchases = new(StringComparer.Ordinal);
        private Purchase _pending;
        private string _committingFlag;
        private int _nextRequest;

        /// <summary>Attaches stock checks and checkout actions to the shop and listens for purchase decisions.</summary>
        public ShopSyncHooks(IHybridTransport transport, HybridPacketRouter router, ItemFlagSyncManager itemSync)
        {
            _transport = transport;
            _itemSync = itemSync;
            _itemSync.IsLocalShopPurchase = name => name == _committingFlag;
            _itemSync.OnShopPurchasePacket += HandleShopPacket;
            _transport.OnPartnerDisconnected += OnPartnerDisconnect;
            On.PlayMakerFSM.OnEnable += OnFsmEnable;
            On.ShopMenuStock.CanBuy += OnCanBuy;
        }

        private void OnFsmEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            orig(self);
            if (self.FsmName != "Confirm Control" || self.Fsm.GetState(GateState) != null)
                return;

            var fsm = self.Fsm;
            var checkout = fsm.GetState(CheckoutState);
            var cancel = fsm.GetState("Reset");
            if (checkout == null || cancel == null)
                return;

            var gate = new FsmState(fsm)
            {
                Name = GateState,
                Actions = new FsmStateAction[] { new CheckoutGate { Hooks = this } },
                Transitions = Array.Empty<FsmTransition>()
            };
            foreach (var transition in fsm.States.SelectMany(state => state.Transitions))
            {
                if (transition.ToState == CheckoutState)
                {
                    transition.ToState = GateState;
                    transition.ToFsmState = gate;
                }
            }

            fsm.States = fsm.States.Append(gate).ToArray();
            checkout.Actions = checkout.Actions.Append(new FinishCheckout { Hooks = this }).ToArray();
        }

        private bool OnCanBuy(On.ShopMenuStock.orig_CanBuy orig, ShopMenuStock self, int itemNum)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return orig(self, itemNum);
            if (_transport.IsConnected && self.stockInv != null && itemNum >= 0 && itemNum < self.stockInv.Length
                && self.stockInv[itemNum])
            {
                string key = self.GetPlayerDataBoolName(itemNum);
                if (ItemFlagSyncManager.IsShopStockKey(key) && IsSold(key))
                    return false;
            }
            return orig(self, itemNum);
        }

        private Purchase RequestShopPurchase(string key)
        {
            if (_pending != null)
            {
                if (_committingFlag != null) Commit(_pending);
                else Cancel(_pending);
            }

            bool localHost = _transport.IsHost;
            var purchase = new Purchase
            {
                Key = key, RequestId = NextRequest(), Expires = Time.unscaledTime + BuyWaitSeconds
            };
            _pending = purchase;
            if (localHost)
            {
                purchase.Decision = Reserve(key, _transport.LocalPlayerId, purchase.RequestId)
                    ? PurchaseDecision.Granted : PurchaseDecision.Denied;
            }
            else
            {
                _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseRequest, key, purchase.RequestId);
            }
            return purchase;
        }

        private int NextRequest()
        {
            if (_nextRequest == int.MaxValue)
                _nextRequest = 0;
            return ++_nextRequest;
        }

        private bool IsSold(string key) =>
            _completedPurchases.Contains(key) || _itemSync.SharedBoolFlags.Contains(key)
            || PlayerData.instance?.GetBoolInternal(key) == true;

        private bool Reserve(string key, ushort owner, int request)
        {
            if (IsSold(key))
                return false;
            bool granted = _hostReservations.TryReserve(key, owner, request, Time.unscaledTime, out var query);
            if (query.Request > 0 && query.Owner == _transport.PartnerPlayerId)
                _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseConfirm, key, query.Request);
            return granted;
        }

        private void HandleShopPacket(SyncPayloadKind kind, string key, ushort sender, int request)
        {
            if (request <= 0)
                return;

            if (_transport.IsHost)
            {
                switch (kind)
                {
                    case SyncPayloadKind.ShopPurchaseRequest:
                        bool granted = Reserve(key, sender, request);
                        _itemSync.SendFlag(granted ? SyncPayloadKind.ShopPurchaseConfirm : SyncPayloadKind.ShopPurchaseReject, key, request);
                        if (!granted && IsSold(key))
                            _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseCompleted, key, request);
                        break;
                    case SyncPayloadKind.ShopPurchaseCommit when _hostReservations.Release(key, sender, request):
                        _completedPurchases.Add(key);
                        _itemSync.ApplyShopPurchase(key, true);
                        _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseCompleted, key, request);
                        MarkSoldInOpenShop(key);
                        break;
                    case SyncPayloadKind.ShopPurchaseAbort:
                        _hostReservations.Abort(key, sender, request);
                        break;
                }
                return;
            }

            var pending = _pending;
            if (kind == SyncPayloadKind.ShopPurchaseCompleted)
            {
                _itemSync.ApplyShopPurchase(key, true);
                MarkSoldInOpenShop(key);
            }
            else if (pending != null && pending.Key == key && pending.RequestId == request)
            {
                if (kind == SyncPayloadKind.ShopPurchaseConfirm)
                    pending.Decision = PurchaseDecision.Granted;
                else if (kind == SyncPayloadKind.ShopPurchaseReject)
                    pending.Decision = PurchaseDecision.Denied;
            }
            else if (kind == SyncPayloadKind.ShopPurchaseConfirm)
            {
                // A replay after checkout or cancellation asks for our final decision.
                // Never enter checkout a second time for an old request.
                _itemSync.SendFlag(IsSold(key) ? SyncPayloadKind.ShopPurchaseCommit
                    : SyncPayloadKind.ShopPurchaseAbort, key, request);
            }
        }

        private void Commit(Purchase purchase)
        {
            if (purchase != _pending)
                return;

            _pending = null;
            _committingFlag = null;
            if (PlayerData.instance?.GetBoolInternal(purchase.Key) != true)
            {
                Cancel(purchase);
                return;
            }

            _itemSync.ApplyShopPurchase(purchase.Key, false);
            if (_transport.IsHost)
            {
                _completedPurchases.Add(purchase.Key);
                _hostReservations.Release(purchase.Key, _transport.LocalPlayerId, purchase.RequestId);
                _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseCompleted, purchase.Key, purchase.RequestId);
            }
            else
            {
                _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseCommit, purchase.Key, purchase.RequestId);
            }
        }

        private void Cancel(Purchase purchase)
        {
            purchase.Decision = PurchaseDecision.Denied;
            if (_pending == purchase)
            {
                _pending = null;
                _committingFlag = null;
            }

            if (_transport.IsHost)
                _hostReservations.Release(purchase.Key, _transport.LocalPlayerId, purchase.RequestId);
            else if (_transport.IsConnected)
                _itemSync.SendFlag(SyncPayloadKind.ShopPurchaseAbort, purchase.Key, purchase.RequestId);
        }

        private static void MarkSoldInOpenShop(string key)
        {
            foreach (var stock in UnityCompat.FindAll<ShopMenuStock>())
            {
                foreach (var item in stock.stockInv ?? Array.Empty<GameObject>())
                {
                    if (!item || !item.activeInHierarchy || !item.TryGetComponent<ShopItemStats>(out var stats)
                        || stats.GetPlayerDataBoolName() != key)
                        continue;

                    stats.SetCanBuy(false);
                    foreach (var sprite in item.GetComponentsInChildren<SpriteRenderer>(true))
                        sprite.color = stats.inactiveColour;
                }
            }
        }

        private void OnPartnerDisconnect(ushort _)
        {
            if (_pending != null)
                _pending.Decision = PurchaseDecision.Denied;
            _pending = null;
            _committingFlag = null;
            _hostReservations.Clear();
            _completedPurchases.Clear();
        }

        /// <summary>Detaches shop hooks and clears the local purchase filter on the item synchronizer.</summary>
        public void Dispose()
        {
            On.PlayMakerFSM.OnEnable -= OnFsmEnable;
            On.ShopMenuStock.CanBuy -= OnCanBuy;
            _transport.OnPartnerDisconnected -= OnPartnerDisconnect;
            _itemSync.OnShopPurchasePacket -= HandleShopPacket;
            _itemSync.IsLocalShopPurchase = null;
        }

        private enum PurchaseDecision : byte { Waiting, Granted, Denied }

        private sealed class Purchase
        {
            public string Key;
            public int RequestId;
            public float Expires;
            public PurchaseDecision Decision;
            public Fsm Checkout;
        }

        private sealed class CheckoutGate : FsmStateAction
        {
            public ShopSyncHooks Hooks;
            private Purchase _purchase;
            private bool _passthrough;

            public override void OnEnter()
            {
                string key = Fsm.Variables.FindFsmString("PD Bool Name")?.Value;
                _passthrough = EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession
                    || !Hooks._transport.IsConnected || !ItemFlagSyncManager.IsShopStockKey(key);
                _purchase = _passthrough ? null : Hooks.RequestShopPurchase(key);
            }

            public override void OnUpdate()
            {
                if (_passthrough)
                {
                    Fsm.SetState(CheckoutState);
                    return;
                }
                if (_purchase == null)
                    return;
                if (_purchase.Decision == PurchaseDecision.Waiting && Time.unscaledTime < _purchase.Expires)
                    return;

                // Stock and Geo are unchanged while the reservation is pending.
                int cost = Fsm.Variables.FindFsmInt("Cost")?.Value ?? -1;
                string selected = Fsm.Variables.FindFsmString("PD Bool Name")?.Value;
                if (_purchase.Decision == PurchaseDecision.Granted &&
                    ShopReservationBook.CanCheckout(_purchase.RequestId, Hooks._pending?.RequestId ?? 0,
                        _purchase.Key, selected, Time.unscaledTime, _purchase.Expires) &&
                    Hooks._transport.IsConnected
                    && !Hooks.IsSold(_purchase.Key) && PlayerData.instance != null && cost >= 0
                    && PlayerData.instance.geo >= cost)
                {
                    _purchase.Checkout = Fsm;
                    Hooks._committingFlag = _purchase.Key;
                    _purchase = null;
                    Fsm.SetState(CheckoutState);
                }
                else
                {
                    Hooks.Cancel(_purchase);
                    _purchase = null;
                    Fsm.SetState("Reset");
                }
            }

            public override void OnExit()
            {
                if (_purchase != null)
                    Hooks.Cancel(_purchase);
                _purchase = null;
            }
        }

        private sealed class FinishCheckout : FsmStateAction
        {
            public ShopSyncHooks Hooks;

            public override void OnEnter()
            {
                if (Hooks._committingFlag != null && Hooks._pending?.Checkout == Fsm)
                    Hooks.Commit(Hooks._pending);
                Finish();
            }
        }
    }
}

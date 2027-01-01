using System;
using System.Collections.Generic;
using UnityEngine;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using EasyHKMP.HybridCoop.Exploration;
using EasyHKMP.HybridCoop.BossInstance;
using EasyHKMP.HybridCoop.Infra;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Testing
{
    /// <summary>
    /// Steam P2P 연결 없이 단일 PC / 오프라인 환경에서 HybridCoop 패킷 흐름과 상태 전이를
    /// 즉시 검증하기 위한 인메모리 더미 루프백 트랜스포트 어댑터.
    ///
    /// [사용 예]
    ///   var (hostTransport, clientTransport) = DummyLoopbackTransport.CreateLinkedPair();
    ///   HybridCoopManager.Bootstrap(hostTransport);
    /// </summary>
    public class DummyLoopbackTransport : IHybridTransport
    {
        /// <summary>Controls whether this endpoint can send and receive loopback packets.</summary>
        public bool IsConnected { get; set; } = true;
        /// <summary>Whether this endpoint plays the host role in the simulation.</summary>
        public bool IsHost { get; }
        /// <summary>Sender ID attached to packets sent by this endpoint.</summary>
        public ushort LocalPlayerId { get; }
        /// <summary>Sender ID used to inject simulated packets from the peer.</summary>
        public ushort PartnerPlayerId { get; }
        /// <summary>Simulated Steam identity for this endpoint, usable offline.</summary>
        public string LocalSteamId { get; }

        /// <summary>One-way delay in unscaled seconds, with nonpositive values delivering immediately.</summary>
        public float SimulatedLatencySeconds { get; set; } = 0f;
        /// <summary>Enables logging of the channel, packet ID and size on send.</summary>
        public bool LogTraffic { get; set; } = true;

        /// <summary>Delivers the packet type, sender ID and payload to local handlers.</summary>
        public event Action<byte, ushort, byte[]> OnPacketReceived;
        /// <summary>Reports the peer's ID when it simulates a disconnect.</summary>
        public event Action<ushort> OnPartnerDisconnected;

        private DummyLoopbackTransport _peer;
        private readonly Queue<QueuedPacket> _pendingQueue = new Queue<QueuedPacket>();

        private struct QueuedPacket
        {
            public float DeliverAtTime;
            public byte PacketTypeId;
            public ushort SenderId;
            public byte[] Payload;
        }

        /// <summary>Creates an endpoint with the specified role and identities before peer linking.</summary>
        public DummyLoopbackTransport(bool isHost, ushort localId, ushort partnerId, string steamId)
        {
            IsHost = isHost;
            LocalPlayerId = localId;
            PartnerPlayerId = partnerId;
            LocalSteamId = steamId;
        }

        /// <summary>
        /// 서로 연결된 Host/Client 더미 어댑터 쌍을 생성합니다.
        /// </summary>
        public static (DummyLoopbackTransport host, DummyLoopbackTransport client) CreateLinkedPair(
            float simulatedLatencySeconds = 0f)
        {
            var host = new DummyLoopbackTransport(true, 0, 1, "STEAM_DUMMY_HOST_0")
            {
                SimulatedLatencySeconds = simulatedLatencySeconds
            };
            var client = new DummyLoopbackTransport(false, 1, 0, "STEAM_DUMMY_CLIENT_1")
            {
                SimulatedLatencySeconds = simulatedLatencySeconds
            };

            host._peer = client;
            client._peer = host;
            return (host, client);
        }

        /// <summary>Forwards a copy on the simulated reliable channel if both endpoints are connected.</summary>
        public void SendReliable(byte packetTypeId, byte[] payload)
        {
            ForwardToPeer("RELIABLE", packetTypeId, payload);
        }

        /// <summary>Uses the same delivery queue as reliable traffic without simulating packet loss.</summary>
        public void SendUnreliable(byte packetTypeId, byte[] payload)
        {
            ForwardToPeer("UNRELIABLE", packetTypeId, payload);
        }

        private void ForwardToPeer(string channel, byte packetTypeId, byte[] payload)
        {
            if (!IsConnected || _peer == null || !_peer.IsConnected) return;

            byte[] copy = new byte[payload.Length];
            Buffer.BlockCopy(payload, 0, copy, 0, payload.Length);

            if (LogTraffic)
            {
                Modding.Logger.Log(
                    $"[Loopback:{(IsHost ? "Host" : "Client")}->{(_peer.IsHost ? "Host" : "Client")}] " +
                    $"{channel} ID={packetTypeId} ({copy.Length}B)");
            }

            if (SimulatedLatencySeconds <= 0f)
            {
                _peer.DeliverNow(packetTypeId, LocalPlayerId, copy);
            }
            else
            {
                _peer._pendingQueue.Enqueue(new QueuedPacket
                {
                    DeliverAtTime = Time.unscaledTime + SimulatedLatencySeconds,
                    PacketTypeId = packetTypeId,
                    SenderId = LocalPlayerId,
                    Payload = copy
                });
            }
        }

        /// <summary>
        /// SimulatedLatencySeconds > 0 일 때 매 프레임 Update()에서 호출해 지연된 패킷을 전달합니다.
        /// </summary>
        public void PumpDelayedPackets()
        {
            while (_pendingQueue.Count > 0 && _pendingQueue.Peek().DeliverAtTime <= Time.unscaledTime)
            {
                var pkt = _pendingQueue.Dequeue();
                DeliverNow(pkt.PacketTypeId, pkt.SenderId, pkt.Payload);
            }
        }

        /// <summary>
        /// 테스트용: 파트너 강제 연결 끊김(Disconnect) 시뮬레이션.
        /// </summary>
        public void SimulateDisconnect()
        {
            IsConnected = false;
            if (_peer != null)
            {
                _peer.OnPartnerDisconnected?.Invoke(LocalPlayerId);
            }
        }

        /// <summary>
        /// 테스트용: 원격 파트너로부터 임의 패킷이 도착한 것처럼 직접 주입합니다.
        /// </summary>
        public void InjectIncomingFromPartner(HybridPacketId packetId, byte[] payload)
        {
            DeliverNow((byte)packetId, PartnerPlayerId, payload);
        }

        private void DeliverNow(byte packetTypeId, ushort senderId, byte[] payload)
        {
            if (!IsConnected) return;
            OnPacketReceived?.Invoke(packetTypeId, senderId, payload);
        }
    }

    /// <summary>
    /// 단일 클라이언트에서 키보드 단축키로 2인 협동 시나리오를 수동 검증하는 디버그 하네스.
    /// - F6: 파트너가 나를 대못으로 1회 타격한 것처럼 시뮬레이션 (ReviveHit)
    /// - F7: 파트너 빈사 진입 시뮬레이션 (동시 빈사 PartyWipe 검증용)
    /// - F8: 파트너 강제 이탈 시뮬레이션 (보스 HP% 유지 1인 재스케일링 검증용)
    /// - F9: 파트너가 보스방 합류 요청(15초 배너)을 보낸 것처럼 시뮬레이션
    /// </summary>
    public class LoopbackDebugHarness : MonoBehaviour
    {
        private DummyLoopbackTransport _localTransport;
        private DummyLoopbackTransport _peerTransport;
        private uint _debugHitSequence;

        /// <summary>Creates a persistent debug object that pumps both endpoints across scene loads.</summary>
        public static LoopbackDebugHarness Attach(DummyLoopbackTransport local, DummyLoopbackTransport peer)
        {
            var go = new GameObject("HybridCoop_LoopbackDebugHarness");
            DontDestroyOnLoad(go);
            var h = go.AddComponent<LoopbackDebugHarness>();
            h._localTransport = local;
            h._peerTransport = peer;
            return h;
        }

        private void Update()
        {
            _localTransport?.PumpDelayedPackets();
            _peerTransport?.PumpDelayedPackets();

            if (_localTransport == null) return;

            if (Input.GetKeyDown(KeyCode.F6))
            {
                var controller = HybridCoopManager.Instance?.Downed;
                if (controller?.IsDowned != true) return;
                // 파트너가 빈사 중인 나를 대못으로 1회 타격
                var hit = new ReviveStatePacket
                {
                    TargetPlayerId = _localTransport.LocalPlayerId,
                    EventType = ReviveEventType.ReviveHit,
                    HitSeq = ++_debugHitSequence,
                    Episode = controller.LocalDownEpisode,
                    Scene = UnitySceneManager.GetActiveScene().name
                };
                _localTransport.InjectIncomingFromPartner(HybridPacketId.ReviveState, hit.Serialize());
            }
            else if (Input.GetKeyDown(KeyCode.F7))
            {
                // 파트너 빈사 진입 시뮬레이션
                var downed = new ReviveStatePacket
                {
                    TargetPlayerId = _localTransport.PartnerPlayerId,
                    EventType = ReviveEventType.EnteredDowned,
                    DownCount = 1,
                    RemainingHits = 3,
                    Episode = (HybridCoopManager.Instance?.Downed.PartnerDownEpisode ?? 0) + 1,
                    Scene = UnitySceneManager.GetActiveScene().name
                };
                _localTransport.InjectIncomingFromPartner(HybridPacketId.ReviveState, downed.Serialize());
            }
            else if (Input.GetKeyDown(KeyCode.F8))
            {
                // 파트너 강제 이탈 시뮬레이션
                _peerTransport?.SimulateDisconnect();
            }
            else if (Input.GetKeyDown(KeyCode.F9))
            {
                // 보스 합류 요청 UI 시뮬레이션
                using (var ms = new System.IO.MemoryStream())
                using (var bw = new System.IO.BinaryWriter(ms))
                {
                    bw.Write((byte)BossInstanceEvent.SummonRequest);
                    bw.Write(1);
                    bw.Write("GG_Mantis_Lords");
                    bw.Write("left1");
                    bw.Write("Crossroads_04");
                    bw.Write("RestBench");
                    bw.Write(1);
                    bw.Write(true);
                    _localTransport.InjectIncomingFromPartner(HybridPacketId.BossInstance, ms.ToArray());
                }
            }
        }
    }
}

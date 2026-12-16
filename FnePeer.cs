// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Fixed Network Equipment Core Library
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Fixed Network Equipment Core Library
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2022-2026 Bryan Biedenkapp, N2PLL
*   Copyright (C) 2024 Caleb, KO4UYJ
*
*/

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;

using fnecore.DMR;
using fnecore.P25;
using fnecore.NXDN;
using fnecore.Analog;
using fnecore.P25.KMM;

namespace fnecore
{
    /// <summary>
    /// Callback used to process a raw network frame.
    /// </summary>
    /// <param name="frame"><see cref="UdpFrame"/></param>
    /// <param name="peerId">Peer ID</param>
    /// <param name="streamId">Stream ID</param>
    /// <returns>True, if the frame was handled, otherwise false.</returns>
    public delegate bool RawNetworkFrame(UdpFrame frame, uint peerId, uint streamId);
    /// <summary>
    /// Callback used to process a raw network frame.
    /// </summary>
    /// <param name="frame"><see cref="UdpFrame"/></param>
    /// <param name="peerId">Peer ID</param>
    /// <param name="streamId">Stream ID</param>
    /// <param name="rtpHeader">RTP Header</param>
    /// <param name="fneHeader">RTP FNE Header</param>
    /// <param name="message">Raw packet message</param>
    /// <returns>True, if the frame was handled, otherwise false.</returns>
    public delegate bool UserPacketHandler(UdpFrame frame, uint peerId, uint streamId,
        RtpHeader rtpHeader, RtpFNEHeader fneHeader, byte[] message);

    /// <summary>
    /// Implements an FNE "peer".
    /// </summary>
    public partial class FnePeer : FneBase
    {
        private const int MAX_MISSED_PEER_PINGS = 5;
        private const int MIN_DMR_NXDN_ANALOG_MESSAGE_LENGTH = 16;
        private const int MIN_P25_MESSAGE_LENGTH = 23;
        private const int RECONNECT_RETRY_MIN_MS = 1000;
        private const int RECONNECT_RETRY_MAX_MS = 30000;

        private UdpReceiver clientTraffic = null;
        private UdpReceiver clientMetadata = null;

        private bool abortListening = false;

        private readonly object reconnectLock = new object();
        private bool trafficReconnectPending = false;
        private bool metadataReconnectPending = false;

        private CancellationTokenSource listenTrafficCancelToken = new CancellationTokenSource();
        private Task listenTrafficTask = null;
        private CancellationTokenSource listenMetadataCancelToken = new CancellationTokenSource();
        private Task listenMetadataTask = null;
        private CancellationTokenSource maintainenceCancelToken = new CancellationTokenSource();
        private Task maintainenceTask = null;

        private PeerInformation info;
        private IPEndPoint masterEndpoint = null;
        private IPEndPoint metadataEndpoint = null;

        private ushort currPktSeq = 0;
        private uint streamId = 0;

        private List<TalkgroupEntry> announcedTGs = new List<TalkgroupEntry>();
        private readonly object haLock = new object();
        private List<PeerHAIPEntry> haIPs = new List<PeerHAIPEntry>();
        private int currentHAIP;

        private int retryCount;
        private int maxRetryCount = Constants.MAX_RETRY_BEFORE_RECONNECT;
        private int unansweredPings;

        private bool trafficLogging;

        private byte[] kmfPresharedKey = null;

        private readonly object keyInventoryLock = new object();
        private readonly Dictionary<uint, PacketBuffer> keyInventoryPackets = new Dictionary<uint, PacketBuffer>();

        private readonly object radioAliasSyncLock = new object();
        private readonly Dictionary<uint, RadioAliasTransfer> radioAliasSyncPackets = new Dictionary<uint, RadioAliasTransfer>();
        private readonly Queue<uint> recentRadioAliasStreams = new Queue<uint>();

        private sealed class RadioAliasTransfer
        {
            public readonly PacketBuffer Buffer = new PacketBuffer(true, "Radio Alias Sync");
            public ushort? LastBlock;
        }

        /*
        ** Properties
        */

        /// <summary>
        /// Gets/sets the peer information.
        /// </summary>
        public PeerInformation Information
        {
            get { return info; }
            set { info = value; }
        }

        /// <summary>
        /// Gets/sets the password used for connecting to a master.
        /// </summary>
        public string Passphrase
        {
            get;
            set;
        }

        /// <summary>
        /// Gets the list of talkgroups announced from the master FNE.
        /// </summary>
        public List<TalkgroupEntry> AnnouncedTGs => announcedTGs;

        /// <summary>
        /// Gets the number of pings sent.
        /// </summary>
        public int PingsSent
        {
            get;
            private set;
        }

        /// <summary>
        /// Gets the number of pings acked.
        /// </summary>
        public int PingsAcked
        {
            get;
            private set;
        }

        /// <summary>
        /// Gets/sets flag indicating whether or not the user packet handler is also handling
        /// protocol packets.
        /// </summary>
        public bool UserProtocolHandler
        {
            get;
            set;
        }

        /*
        ** Events/Callbacks
        */

        /// <summary>
        /// Event action that handles a raw network frame directly.
        /// </summary>
        public RawNetworkFrame NetworkFrameHandler = null;
        /// <summary>
        /// Event action that handles a RTP network packet.
        /// </summary>
        public UserPacketHandler UserPacketHandler = null;

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="FnePeer"/> class.
        /// </summary>
        /// <param name="systemName"></param>
        /// <param name="peerId"></param>
        /// <param name="address"></param>
        /// <param name="port"></param>
        /// <param name="presharedKey"></param>
        /// <param name="trafficLogging"></param>
        public FnePeer(string systemName, uint peerId, string address, int port, string presharedKey = null, bool trafficLogging = false) : this(systemName, peerId, new IPEndPoint(IPAddress.Parse(address), port), presharedKey)
        {
            this.trafficLogging = trafficLogging;
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FnePeer"/> class.
        /// </summary>
        /// <param name="systemName"></param>
        /// <param name="peerId"></param>
        /// <param name="endpoint"></param>
        /// <param name="presharedKey"></param>
        /// <param name="trafficLogging"></param>
        public FnePeer(string systemName, uint peerId, IPEndPoint endpoint, string presharedKey = null, bool trafficLogging = false) : base(systemName, peerId)
        {
            masterEndpoint = endpoint;
            metadataEndpoint = new IPEndPoint(endpoint.Address, endpoint.Port + 1);
            clientTraffic = new UdpReceiver();
            clientMetadata = new UdpReceiver();

            if (presharedKey != null)
            {
                byte[] parsedPresharedKey = FneUtils.ConvertHexStringToPresharedKey(presharedKey);
                clientTraffic.SetPresharedKey(parsedPresharedKey);
                clientMetadata.SetPresharedKey(parsedPresharedKey);
            }

            info = new PeerInformation();
            info.PeerID = peerId;
            info.State = ConnectionState.WAITING_LOGIN;

            UserProtocolHandler = false;

            PingsAcked = 0;

            this.trafficLogging = trafficLogging;
        }

        /// <summary>
        /// Sets the KMF preshared key used to decrypt encrypted key material in KEY_RSP.
        /// </summary>
        /// <param name="presharedKey">32-byte preshared key.</param>
        public void SetKMFPresharedKey(byte[] presharedKey)
        {
            if (presharedKey == null)
            {
                kmfPresharedKey = null;
                return;
            }

            kmfPresharedKey = new byte[presharedKey.Length];
            Buffer.BlockCopy(presharedKey, 0, kmfPresharedKey, 0, presharedKey.Length);
        }

        /// <summary>
        /// Sets the KMF preshared key used to decrypt encrypted key material in KEY_RSP.
        /// </summary>
        /// <param name="presharedKeyHex">64-character hexadecimal key.</param>
        public void SetKMFPresharedKey(string presharedKeyHex)
        {
            if (presharedKeyHex == null)
            {
                kmfPresharedKey = null;
                return;
            }

            SetKMFPresharedKey(FneUtils.ConvertHexStringToPresharedKey(presharedKeyHex));
        }

        /// <summary>
        /// Starts the main execution loop for this <see cref="FnePeer"/>.
        /// </summary>
        public override void Start()
        {
            if (isStarted)
                throw new InvalidOperationException("Cannot start listening when already started.");

            Logger(LogLevel.INFO, $"({systemName}) starting network services, {masterEndpoint}");

            // attempt initial connection
            try
            {
                clientTraffic.Connect(masterEndpoint);
                clientMetadata.Connect(metadataEndpoint);
            }
            catch (SocketException se)
            {
                Log(LogLevel.FATAL, $"({systemName}) SOCKET ERROR: {se.SocketErrorCode}; {se.Message}");
            }

            abortListening = false;
            listenTrafficTask = Task.Factory.StartNew(ListenTraffic, listenTrafficCancelToken.Token);
            listenMetadataTask = Task.Factory.StartNew(ListenMetadata, listenMetadataCancelToken.Token);
            maintainenceTask = Task.Factory.StartNew(Maintainence, maintainenceCancelToken.Token);

            isStarted = true;
        }

        /// <summary>
        /// Starts the main execution loop for this <see cref="FnePeer"/> without starting the maintainence task.
        /// </summary>
        /// <remarks>Normally, the maintainence task is used to send periodic pings to the master. However, this method is 
        /// useful for when the user wants to handle initial login and ping scheduling manually.</remarks>
        public void StartWithoutMaintainence()
        {
            if (isStarted)
                throw new InvalidOperationException("Cannot start listening when already started.");

            Logger(LogLevel.INFO, $"({systemName}) starting network services, {masterEndpoint}");

            // attempt initial connection
            try
            {
                clientTraffic.Connect(masterEndpoint);
                clientMetadata.Connect(metadataEndpoint);
            }
            catch (SocketException se)
            {
                Log(LogLevel.FATAL, $"({systemName}) SOCKET ERROR: {se.SocketErrorCode}; {se.Message}");
            }

            abortListening = false;
            listenTrafficTask = Task.Factory.StartNew(ListenTraffic, listenTrafficCancelToken.Token);
            listenMetadataTask = Task.Factory.StartNew(ListenMetadata, listenMetadataCancelToken.Token);

            isStarted = true;
        }

        /// <summary>
        /// Stops the main execution loop for this <see cref="FnePeer"/>.
        /// </summary>
        public override void Stop()
        {
            if (!isStarted)
                throw new InvalidOperationException("Cannot stop listening when not started.");

            Logger(LogLevel.INFO, $"({systemName}) stopping network services, {masterEndpoint}");
            ClearRadioAliasSyncRequests();

            // send shutdown opcode to server (best effort, the network may already be gone)
            try
            {
                SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_RPT_CLOSING, Constants.NET_SUBFUNC_NOP), new byte[1], 1, CreateStreamID(), true);
            }
            catch (Exception ex) when (ex is SocketException || ex is InvalidOperationException)
            {
                Log(LogLevel.WARNING, $"({systemName}) Failed to send closing to {masterEndpoint}; {ex.Message}");
            }

            // stop UDP listen traffic task
            if (listenTrafficTask != null)
            {
                abortListening = true;
                listenTrafficCancelToken.Cancel();

                try
                {
                    listenTrafficTask.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { /* stub */ }
                finally
                {
                    listenTrafficCancelToken.Dispose();
                }
            }

            // stop UDP listen metadata task
            if (listenMetadataTask != null)
            {
                listenMetadataCancelToken.Cancel();

                try
                {
                    listenMetadataTask.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { /* stub */ }
                finally
                {
                    listenMetadataCancelToken.Dispose();
                }
            }

            // stop maintainence task
            if (maintainenceTask != null)
            {
                maintainenceCancelToken.Cancel();

                try
                {
                    maintainenceTask.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { /* stub */ }
                finally
                {
                    maintainenceCancelToken.Dispose();
                }
            }

            // close the sockets; the listen routines may be waiting on a receive that never
            // completes if the network is gone
            abortListening = true;
            clientTraffic.Close();
            clientMetadata.Close();

            isStarted = false;
        }

        /// <summary>
        /// Helper to send a raw UDP traffic frame.
        /// </summary>
        /// <param name="frame">UDP frame to send</param>
        public void SendTraffic(UdpFrame frame)
        {
            if (RawPacketTrace)
                Log(LogLevel.DEBUG, $"({systemName}) Network Sent (to {frame.Endpoint}) -- {FneUtils.HexDump(frame.Message, 0)}");

            clientTraffic.Send(frame);
        }

        /// <summary>
        /// Helper to send a data message to the master.
        /// </summary>
        /// <param name="opcode">Opcode</param>
        /// <param name="message">Byte array containing message to send</param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId"></param>
        /// <param name="forceZeroStream"></param>
        public void SendMasterTraffic(Tuple<byte, byte> opcode, byte[] message, ushort pktSeq, uint streamId = 0, bool forceZeroStream = false)
        {
            if (streamId == 0 && !forceZeroStream)
                streamId = this.streamId;

            SendTraffic(new UdpFrame()
            {
                Endpoint = masterEndpoint,
                Message = WriteFrame(message, peerId, this.peerId, opcode, pktSeq, streamId)
            });
        }

        /// <summary>
        /// Helper to send a raw UDP metadata frame.
        /// </summary>
        /// <param name="frame">UDP frame to send</param>
        public void SendMetadata(UdpFrame frame)
        {
            if (RawPacketTrace)
                Log(LogLevel.DEBUG, $"({systemName}) Network Sent (to {frame.Endpoint}) -- {FneUtils.HexDump(frame.Message, 0)}");

            clientMetadata.Send(frame);
        }

        /// <summary>
        /// Helper to send a metadata message to the master metadata endpoint.
        /// </summary>
        /// <param name="opcode">Opcode</param>
        /// <param name="message">Byte array containing message to send</param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId"></param>
        /// <param name="forceZeroStream"></param>
        public void SendMasterMetadata(Tuple<byte, byte> opcode, byte[] message, ushort pktSeq, uint streamId = 0, bool forceZeroStream = false)
        {
            if (streamId == 0 && !forceZeroStream)
                streamId = this.streamId;

            SendMetadata(new UdpFrame()
            {
                Endpoint = metadataEndpoint,
                Message = WriteFrame(message, peerId, this.peerId, opcode, pktSeq, streamId)
            });
        }

        /// <summary>
        /// Helper to send a data message to the master.
        /// </summary>
        /// <param name="opcode">Opcode</param>
        /// <param name="message">Byte array containing message to send</param>
        public void SendMasterTraffic(Tuple<byte, byte> opcode, byte[] message)
        {
            SendMasterTraffic(opcode, message, pktSeq());
        }

        /// <summary>
        /// Helper to send group affiliation announcements to the master.
        /// </summary>
        /// <param name="srcId"></param>
        /// <param name="dstId"></param>
        public void SendMasterGroupAffiliation(uint srcId, uint dstId)
        {
            // send message to master
            byte[] res = new byte[6];

            FneUtils.Write3Bytes(srcId, ref res, 0);
            FneUtils.Write3Bytes(dstId, ref res, 3);

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_ANNOUNCE, Constants.NET_ANNC_SUBFUNC_GRP_AFFIL), res, 0, 0, true);
        }

        /// <summary>
        /// Helper to send group affiliation dictionary to the master
        /// </summary>
        /// <param name="affs"></param>
        public void SendMasterAffiliationUpdate(List<Tuple<uint, uint>> affs)
        {
            int bufferSize = 4 + (affs.Count * 8);
            byte[] buffer = new byte[bufferSize];

            FneUtils.WriteBytes((uint)affs.Count, ref buffer, 0);

            int offset = 4;
            foreach (var entry in affs)
            {
                FneUtils.Write3Bytes(entry.Item1, ref buffer, offset);
                FneUtils.Write3Bytes(entry.Item2, ref buffer, offset + 4);

                offset += 8;
            }

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_ANNOUNCE, Constants.NET_ANNC_SUBFUNC_AFFILS), buffer, 0, 0, true);
        }

        /// <summary>
        /// Helper to send group affiliation removal announcement to the master.
        /// </summary>
        /// <param name="srcId"></param>
        public void SendMasterGroupAffiliationRemoval(uint srcId)
        {
            // send message to master
            byte[] res = new byte[3];

            FneUtils.Write3Bytes(srcId, ref res, 0);

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_ANNOUNCE, Constants.NET_ANNC_SUBFUNC_GRP_UNAFFIL), res, 0, 0, true);
        }

        /// <summary>
        /// Helper to send unit registration announcements to the master.
        /// </summary>
        /// <param name="srcId"></param>
        public void SendMasterUnitRegistration(uint srcId)
        {
            // send message to master
            byte[] res = new byte[3];

            FneUtils.Write3Bytes(srcId, ref res, 0);

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_ANNOUNCE, Constants.NET_ANNC_SUBFUNC_UNIT_REG), res, 0, 0, true);
        }

        /// <summary>
        /// Helper to send unit deregistration announcements to the master.
        /// </summary>
        /// <param name="srcId"></param>
        public void SendMasterUnitDeRegistration(uint srcId)
        {
            // send message to master
            byte[] res = new byte[3];

            FneUtils.Write3Bytes(srcId, ref res, 0);

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_ANNOUNCE, Constants.NET_ANNC_SUBFUNC_UNIT_DEREG), res, 0, 0, true);
        }

        /// <summary>
        /// Helper to request the master's radio alias list.
        /// </summary>
        /// <returns>Stream ID used for the request.</returns>
        public uint SendMasterRadioAliasSync()
        {
            uint requestStreamId;
            lock (radioAliasSyncLock)
            {
                if (!isStarted || info.State != ConnectionState.RUNNING)
                    throw new InvalidOperationException("The peer must be connected before requesting radio aliases.");
                do { requestStreamId = CreateStreamID(); }
                while (requestStreamId == 0 || radioAliasSyncPackets.ContainsKey(requestStreamId) || recentRadioAliasStreams.Contains(requestStreamId));
                radioAliasSyncPackets[requestStreamId] = new RadioAliasTransfer();
                // Remember a bounded set of requests so a late NAK after cancellation cannot reset the peer.
                recentRadioAliasStreams.Enqueue(requestStreamId);
                if (recentRadioAliasStreams.Count > 32)
                    recentRadioAliasStreams.Dequeue();
            }

            try
            {
                // The FNE frame reader rejects empty payloads, even for request-only opcodes.
                SendMasterMetadata(CreateOpcode(Constants.NET_FUNC_RADIO_ALIAS_SYNC, Constants.NET_SUBFUNC_NOP), new byte[1],
                    Constants.RtpCallEndSeq, requestStreamId, false);
            }
            catch
            {
                CancelRadioAliasSync(requestStreamId);
                throw;
            }
            return requestStreamId;
        }

        /// <summary>
        /// Releases an alias request after caller cancellation or timeout; late fragments are ignored.
        /// </summary>
        /// <param name="requestStreamId">Stream ID returned by SendMasterRadioAliasSync.</param>
        public void CancelRadioAliasSync(uint requestStreamId)
        {
            lock (radioAliasSyncLock)
            {
                if (radioAliasSyncPackets.Remove(requestStreamId, out RadioAliasTransfer transfer))
                    transfer.Buffer.Clear();
            }
        }

        /// <summary>
        /// Releases incomplete transfers when the peer connection ends.
        /// </summary>
        private void ClearRadioAliasSyncRequests()
        {
            uint[] requests;
            lock (radioAliasSyncLock)
            {
                requests = radioAliasSyncPackets.Keys.ToArray();
                foreach (RadioAliasTransfer transfer in radioAliasSyncPackets.Values)
                    transfer.Buffer.Clear();
                radioAliasSyncPackets.Clear();
            }
            foreach (uint request in requests)
                FireRadioAliasSyncFailed(new RadioAliasSyncFailedEvent(peerId, request,
                    new IOException("Peer disconnected during radio alias sync.")));
        }

        /// <summary>
        /// Processes alias replies without changing the active voice stream or packet sequence.
        /// </summary>
        private bool HandleRadioAliasSyncFrame(uint targetPeerId, uint responseStreamId, byte function, byte[] message)
        {
            if (function != Constants.NET_FUNC_RADIO_ALIAS_SYNC && function != Constants.NET_FUNC_NAK)
                return false;

            RadioAliasSyncEvent completed = null;
            RadioAliasSyncFailedEvent failed = null;
            lock (radioAliasSyncLock)
            {
                if (targetPeerId != peerId)
                    return function == Constants.NET_FUNC_RADIO_ALIAS_SYNC;

                // Explicit connection/ACL resets still belong to the normal peer state machine.
                ConnectionMSTNAK reason = message.Length >= 12 ? (ConnectionMSTNAK)FneUtils.ToUInt16(message, 10) : ConnectionMSTNAK.INVALID;
                if (function == Constants.NET_FUNC_NAK && (reason == ConnectionMSTNAK.PEER_RESET || reason == ConnectionMSTNAK.PEER_ACL))
                    return false;
                if (!radioAliasSyncPackets.TryGetValue(responseStreamId, out RadioAliasTransfer transfer))
                    return function == Constants.NET_FUNC_RADIO_ALIAS_SYNC || recentRadioAliasStreams.Contains(responseStreamId);

                if (function == Constants.NET_FUNC_NAK)
                {
                    failed = new RadioAliasSyncFailedEvent(peerId, responseStreamId,
                        new IOException("The FNE rejected the radio alias request."));
                }
                else
                {
                    try
                    {
                        if (message.Length != PacketBuffer.FRAG_SIZE)
                            throw new InvalidDataException("Invalid radio alias fragment.");

                        uint size = FneUtils.ToUInt32(message, 0);
                        uint compressed = FneUtils.ToUInt32(message, 4);
                        bool extended = compressed > 256U * PacketBuffer.FRAG_BLOCK_SIZE;
                        ushort block = extended ? FneUtils.ToUInt16(message, 8) : message[8];
                        ushort lastBlock = extended ? FneUtils.ToUInt16(message, 10) : message[9];
                        uint blockSize = (uint)(extended ? PacketBuffer.EXTENDED_FRAG_BLOCK_SIZE : PacketBuffer.FRAG_BLOCK_SIZE);
                        uint blockCount = (uint)lastBlock + 1U;

                        bool hasSizeMetadata = extended || block == 0;
                        if (block > lastBlock || (!extended && block != 0 && (size != 0 || compressed != 0)) ||
                            (hasSizeMetadata && (size == 0 || compressed == 0 || size > 8U * 1024U * 1024U || compressed > 8U * 1024U * 1024U ||
                            compressed > blockCount * blockSize || compressed <= (blockCount - 1U) * blockSize)))
                            throw new InvalidDataException("Invalid radio alias fragment.");
                        if (transfer.LastBlock.HasValue && transfer.LastBlock != lastBlock)
                            throw new InvalidDataException("Radio alias fragment count changed during transfer.");
                        transfer.LastBlock = lastBlock;
                        if (transfer.Buffer.Decode(message, out byte[] payload, out uint length))
                            completed = new RadioAliasSyncEvent(peerId, responseStreamId, payload, length);
                        else if (transfer.Buffer.Fragments.Count == 0)
                            throw new InvalidDataException("Radio alias reassembly failed.");
                    }
                    catch (Exception ex)
                    {
                        failed = new RadioAliasSyncFailedEvent(peerId, responseStreamId,
                            ex as InvalidDataException ?? new InvalidDataException("Invalid radio alias transfer.", ex));
                    }
                }

                if (completed != null || failed != null)
                {
                    transfer.Buffer.Clear();
                    radioAliasSyncPackets.Remove(responseStreamId);
                }
            }

            // Application callbacks run outside the transfer lock.
            if (completed != null)
                FireRadioAliasSync(completed);
            if (failed != null)
            {
                Log(LogLevel.WARNING, $"({systemName}) RADIO_ALIAS_SYNC stream {responseStreamId}: {failed.Error.Message}");
                FireRadioAliasSyncFailed(failed);
            }
            return true;
        }

        /// <summary>
        /// Helper to send a key request to the master
        /// </summary>
        /// <param name="algId"></param>
        /// <param name="kId"></param>
        /// <param name="srcLLId"></param>
        public void SendMasterKeyRequest(byte algId, ushort kId, uint srcLLId = 0)
        {
            byte[] res = new byte[32];

            KmmModifyKey modifyKey = new KmmModifyKey
            {
                AlgId = algId,
                KeyId = kId,
                SrcLlId = srcLLId
            };

            KeysetItem ks = new KeysetItem
            {
                KeysetId = 0,
                AlgId = algId,
                KeyLength = 32
            };

            modifyKey.KeysetItem = ks;
            modifyKey.MessageLength = 21;

            byte[] payload = new byte[modifyKey.MessageLength];

            modifyKey.Encode(payload);

            Array.Copy(payload, 0, res, 11, payload.Length);

            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_KEY_REQ, Constants.NET_SUBFUNC_NOP), res, Constants.RtpCallEndSeq, 0, true);
        }

        /// <summary>
        /// Helper to send a key inventory request to the master.
        /// </summary>
        /// <param name="remoteAccessPassword">Remote access password configured on the FNE.</param>
        /// <returns>Stream ID used for the request.</returns>
        public uint SendMasterKeyInventoryRequest(string remoteAccessPassword)
        {
            if (string.IsNullOrEmpty(Passphrase))
                throw new InvalidOperationException("Passphrase must be set before requesting key inventory.");

            if (remoteAccessPassword == null)
                throw new ArgumentNullException(nameof(remoteAccessPassword));

            byte[] req = new byte[80];

            byte[] peerSalt = new byte[4];
            byte[] remoteSalt = new byte[4];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(peerSalt);
                rng.GetBytes(remoteSalt);
            }

            byte[] peerPasswordBytes = Encoding.ASCII.GetBytes(Passphrase);
            byte[] peerHashInput = new byte[peerSalt.Length + peerPasswordBytes.Length];
            Buffer.BlockCopy(peerSalt, 0, peerHashInput, 0, peerSalt.Length);
            Buffer.BlockCopy(peerPasswordBytes, 0, peerHashInput, peerSalt.Length, peerPasswordBytes.Length);
            byte[] peerHash = FneUtils.sha256_hash(peerHashInput);

            byte[] remotePasswordBytes = Encoding.ASCII.GetBytes(remoteAccessPassword);
            byte[] remoteHashInput = new byte[remoteSalt.Length + remotePasswordBytes.Length];
            Buffer.BlockCopy(remoteSalt, 0, remoteHashInput, 0, remoteSalt.Length);
            Buffer.BlockCopy(remotePasswordBytes, 0, remoteHashInput, remoteSalt.Length, remotePasswordBytes.Length);
            byte[] remoteHash = FneUtils.sha256_hash(remoteHashInput);

            Buffer.BlockCopy(peerHash, 0, req, 8, 32);
            Buffer.BlockCopy(peerSalt, 0, req, 40, 4);
            Buffer.BlockCopy(remoteHash, 0, req, 44, 32);
            Buffer.BlockCopy(remoteSalt, 0, req, 76, 4);

            uint requestStreamId = CreateStreamID();
            SendMasterMetadata(CreateOpcode(Constants.NET_FUNC_KEYS_INVENTORY, Constants.NET_SUBFUNC_NOP), req,
                Constants.RtpCallEndSeq, requestStreamId, false);

            return requestStreamId;
        }

        /// <summary>
        /// Helper to send a key update request and stream a chunked key container to the master.
        /// </summary>
        /// <param name="keyContainer">Raw key container bytes.</param>
        /// <param name="remoteAccessPassword">Remote access password configured on the FNE.</param>
        /// <param name="paceMs">Inter-fragment pacing in milliseconds.</param>
        /// <returns>Stream ID used for the request/transfer.</returns>
        public uint SendMasterKeyUpdateRequest(byte[] keyContainer, string remoteAccessPassword, int paceMs = 60)
        {
            if (keyContainer == null)
                throw new ArgumentNullException(nameof(keyContainer));

            if (keyContainer.Length == 0)
                throw new ArgumentException("Key container cannot be empty.", nameof(keyContainer));

            if (string.IsNullOrEmpty(Passphrase))
                throw new InvalidOperationException("Passphrase must be set before requesting key update.");

            if (remoteAccessPassword == null)
                throw new ArgumentNullException(nameof(remoteAccessPassword));

            // Phase 1: authenticate key update request.
            byte[] authReq = new byte[80];

            byte[] peerSalt = new byte[4];
            byte[] remoteSalt = new byte[4];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(peerSalt);
                rng.GetBytes(remoteSalt);
            }

            byte[] peerPasswordBytes = Encoding.ASCII.GetBytes(Passphrase);
            byte[] peerHashInput = new byte[peerSalt.Length + peerPasswordBytes.Length];
            Buffer.BlockCopy(peerSalt, 0, peerHashInput, 0, peerSalt.Length);
            Buffer.BlockCopy(peerPasswordBytes, 0, peerHashInput, peerSalt.Length, peerPasswordBytes.Length);
            byte[] peerHash = FneUtils.sha256_hash(peerHashInput);

            byte[] remotePasswordBytes = Encoding.ASCII.GetBytes(remoteAccessPassword);
            byte[] remoteHashInput = new byte[remoteSalt.Length + remotePasswordBytes.Length];
            Buffer.BlockCopy(remoteSalt, 0, remoteHashInput, 0, remoteSalt.Length);
            Buffer.BlockCopy(remotePasswordBytes, 0, remoteHashInput, remoteSalt.Length, remotePasswordBytes.Length);
            byte[] remoteHash = FneUtils.sha256_hash(remoteHashInput);

            Buffer.BlockCopy(peerHash, 0, authReq, 8, 32);
            Buffer.BlockCopy(peerSalt, 0, authReq, 40, 4);
            Buffer.BlockCopy(remoteHash, 0, authReq, 44, 32);
            Buffer.BlockCopy(remoteSalt, 0, authReq, 76, 4);

            uint requestStreamId = CreateStreamID();
            SendMasterMetadata(CreateOpcode(Constants.NET_FUNC_KEYS_UPDATE, Constants.NET_SUBFUNC_NOP), authReq,
                Constants.RtpCallEndSeq, requestStreamId, false);

            // Phase 2: send compressed/chunked key container payload.
            PacketBuffer pkt = new PacketBuffer(true, "Remote EKC, Key Update");
            pkt.Encode(keyContainer);

            foreach (var fragment in pkt.Fragments.OrderBy(x => x.Key))
            {
                SendMasterMetadata(CreateOpcode(Constants.NET_FUNC_KEYS_UPDATE, Constants.NET_SUBFUNC_NOP), fragment.Value.Data,
                    0, requestStreamId, false);

                if (paceMs > 0)
                    Thread.Sleep(paceMs);
            }

            pkt.Clear();
            return requestStreamId;
        }

        /// <summary>
        /// Decrypts encrypted key material using the configured KMF preshared key.
        /// </summary>
        /// <param name="encryptedKey">Encrypted key material.</param>
        /// <param name="presharedKey">KMF preshared key.</param>
        /// <returns>Decrypted key material.</returns>
        private static byte[] DecryptPeerEncryptedKey(byte[] encryptedKey, byte[] presharedKey)
        {
            if (encryptedKey == null)
                throw new ArgumentNullException(nameof(encryptedKey));
            if (presharedKey == null)
                throw new ArgumentNullException(nameof(presharedKey));

            byte[] paddedEncryptedKey = new byte[32];
            Buffer.BlockCopy(encryptedKey, 0, paddedEncryptedKey, 0, Math.Min(encryptedKey.Length, paddedEncryptedKey.Length));

            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                aes.Key = presharedKey;

                using (ICryptoTransform decryptor = aes.CreateDecryptor())
                {
                    return decryptor.TransformFinalBlock(paddedEncryptedKey, 0, paddedEncryptedKey.Length);
                }
            }
        }

        /// <summary>
        /// Helper to update the RTP packet sequence.
        /// </summary>
        /// <param name="reset"></param>
        /// <returns>RTP packet sequence.</returns>
        public ushort pktSeq(bool reset = false)
        {
            if (reset)
            {
                currPktSeq = 0;
                return currPktSeq;
            }

            ushort curr = currPktSeq;
            ++currPktSeq;
            if (currPktSeq > (Constants.RtpCallEndSeq - 1))
                currPktSeq = 0;

            return curr;
        }

        /// <summary>
        /// Helper to reconnect a UDP socket from within a listen or maintainence routine.
        /// </summary>
        /// <remarks>The listen and maintainence routines are async void, an exception thrown here would
        /// terminate the process; instead a failed reconnect is retried, with backoff, until it succeeds or
        /// the peer is stopped.</remarks>
        /// <param name="client">UDP socket to reconnect</param>
        /// <param name="endpoint">Endpoint to reconnect to</param>
        private void TryReconnect(UdpReceiver client, IPEndPoint endpoint)
        {
            // stopping; the socket was closed on purpose
            if (abortListening)
                return;

            // a retry already owns this socket
            lock (reconnectLock)
            {
                if (client == clientTraffic ? trafficReconnectPending : metadataReconnectPending)
                    return;
            }

            if (!ConnectSocket(client, endpoint))
                RetryReconnect(client);
        }

        /// <summary>
        /// Helper to connect a UDP socket.
        /// </summary>
        /// <param name="client">UDP socket to connect</param>
        /// <param name="endpoint">Endpoint to connect to</param>
        /// <returns>True, if the socket connected or was closed by <see cref="Stop"/>, otherwise false.</returns>
        private bool ConnectSocket(UdpReceiver client, IPEndPoint endpoint)
        {
            try
            {
                client.Connect(endpoint);
                return true;
            }
            catch (SocketException se)
            {
                Log(LogLevel.ERROR, $"({systemName}) Failed to reconnect to {endpoint}; {se.SocketErrorCode}; {se.Message}");
                return false;
            }
            catch (ObjectDisposedException)
            {
                // closed by Stop(); nothing to retry
                return true;
            }
        }

        /// <summary>
        /// Internal routine to retry a failed reconnect until it succeeds or the peer is stopped, waiting
        /// <see cref="RECONNECT_RETRY_MIN_MS"/> before the first attempt and doubling the wait after each
        /// failure, up to <see cref="RECONNECT_RETRY_MAX_MS"/>.
        /// </summary>
        /// <param name="client">UDP socket to reconnect</param>
        private async void RetryReconnect(UdpReceiver client)
        {
            bool traffic = client == clientTraffic;
            lock (reconnectLock)
            {
                if (traffic ? trafficReconnectPending : metadataReconnectPending)
                    return;

                if (traffic)
                    trafficReconnectPending = true;
                else
                    metadataReconnectPending = true;
            }

            try
            {
                int delay = RECONNECT_RETRY_MIN_MS;
                while (!abortListening)
                {
                    Log(LogLevel.WARNING, $"({systemName}) Retrying reconnect in {delay / 1000}s");
                    await Task.Delay(delay);
                    if (abortListening)
                        break;

                    // re-read the endpoint each attempt, the master may have rotated to another HA endpoint
                    IPEndPoint endpoint = traffic ? masterEndpoint : metadataEndpoint;
                    if (ConnectSocket(client, endpoint))
                    {
                        Log(LogLevel.INFO, $"({systemName}) Reconnected to {endpoint}");
                        break;
                    }

                    delay = Math.Min(delay * 2, RECONNECT_RETRY_MAX_MS);
                }
            }
            catch (Exception ex)
            {
                Log(LogLevel.ERROR, $"({systemName}) Reconnect retry failed; {ex.Message}");
            }
            finally
            {
                lock (reconnectLock)
                {
                    if (traffic)
                        trafficReconnectPending = false;
                    else
                        metadataReconnectPending = false;
                }
            }
        }

        /// <summary>
        /// Helper to rotate the master endpoint to the next HA endpoint.
        /// </summary>
        private void RotateMasterEndpont()
        {
            ClearRadioAliasSyncRequests();

            // the listen and maintainence routines may rotate at the same time, and HA parameters from the
            // master may replace the HA IP list mid-rotation
            lock (haLock)
            {
                // are we rotating IPs for HA reconnect?
                if (haIPs.Count() > 0 && retryCount > 0U && maxRetryCount == Constants.MAX_RETRY_HA_RECONNECT)
                {

                    PeerHAIPEntry entry = haIPs[currentHAIP];
                    currentHAIP++;

                    if (currentHAIP >= haIPs.Count)
                    {
                        currentHAIP = 0;
                    }

                    Log(LogLevel.ERROR, $"({systemName}) Not connected or lost connection to {masterEndpoint}; trying next HA {entry.EndPoint}...");
                    masterEndpoint = entry.EndPoint;
                    metadataEndpoint = new IPEndPoint(masterEndpoint.Address, masterEndpoint.Port + 1);
                }

                ++retryCount;
            }
        }

        /// <summary>
        /// Helper to determine the DMR data type from the DMR packet flags.
        /// </summary>
        /// <param name="bits">DMR packet flags.</param>
        /// <returns></returns>
        private static DMRDataType GetDMRDataType(byte bits)
        {
            if ((bits & 0x20) == 0x20)
                return (DMRDataType)(bits & 0x0F);

            return DMRDataType.IDLE;
        }

        /// <summary>
        /// Helper to validate the minimum payload length for a protocol packet.
        /// </summary>
        /// <param name="subFunction">Protocol sub-function.</param>
        /// <param name="messageLength">Payload message length.</param>
        /// <returns></returns>
        private static bool IsProtocolPayloadLengthValid(byte subFunction, int messageLength)
        {
            switch (subFunction)
            {
                case Constants.NET_PROTOCOL_SUBFUNC_DMR:
                case Constants.NET_PROTOCOL_SUBFUNC_NXDN:
                case Constants.NET_PROTOCOL_SUBFUNC_ANALOG:
                    return messageLength >= MIN_DMR_NXDN_ANALOG_MESSAGE_LENGTH;

                case Constants.NET_PROTOCOL_SUBFUNC_P25:
                    return messageLength >= MIN_P25_MESSAGE_LENGTH;

                default:
                    return true;
            }
        }

        /// <summary>
        /// Internal UDP listen traffic routine.
        /// </summary>
        private async void ListenTraffic()
        {
            CancellationToken ct = listenTrafficCancelToken.Token;
            ct.ThrowIfCancellationRequested();

            while (!abortListening)
            {
                try
                {
                    UdpFrame frame = await clientTraffic.Receive();
                    if (RawPacketTrace)
                        Log(LogLevel.DEBUG, $"Traffic Network Received (from {frame.Endpoint}) -- {FneUtils.HexDump(frame.Message, 0)}");

                    // decode RTP frame
                    if (frame.Message.Length <= 0)
                        continue;

                    RtpHeader rtpHeader;
                    RtpFNEHeader fneHeader;
                    int messageLength = 0;
                    byte[] message = ReadFrame(frame, out messageLength, out rtpHeader, out fneHeader);
                    if (message == null)
                    {
                        Log(LogLevel.ERROR, $"({systemName}) Malformed packet (from {frame.Endpoint}); failed to decode RTP frame");
                        continue;
                    }

                    if (message.Length < 1)
                    {
                        Log(LogLevel.WARNING, $"({systemName}) Malformed packet (from {frame.Endpoint}) -- {FneUtils.HexDump(message, 0)}");
                        continue;
                    }

                    // validate frame endpoint (traffic or metadata channel)
                    if (frame.Endpoint.ToString() == masterEndpoint.ToString())
                    {
                        uint peerId = fneHeader.PeerID;

                        if (HandleRadioAliasSyncFrame(peerId, fneHeader.StreamID, fneHeader.Function, message))
                            continue;

                        if (streamId != fneHeader.StreamID)
                            pktSeq(true);

                        // update current peer stream ID
                        streamId = fneHeader.StreamID;

                        // see if the peer is defining its own frame handler, if it is try to handle the frame there
                        if (NetworkFrameHandler != null)
                        {
                            if (NetworkFrameHandler(frame, peerId, streamId))
                                continue;
                        }

                        // process incoming message frame opcodes
                        switch (fneHeader.Function)
                        {
                            case Constants.NET_FUNC_PROTOCOL:
                                {
                                    // are we handling protocol packets with the user packet handler?
                                    if (UserPacketHandler != null && UserProtocolHandler)
                                    {
                                        UserPacketHandler(frame, peerId, streamId, rtpHeader, fneHeader, message);
                                        break;
                                    }

                                    if (!IsProtocolPayloadLengthValid(fneHeader.SubFunction, message.Length))
                                    {
                                        Log(LogLevel.WARNING, $"({systemName}) Malformed protocol packet (from {frame.Endpoint}); " +
                                            $"payload is too short for sub-function {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                        break;
                                    }

                                    if (fneHeader.SubFunction == Constants.NET_PROTOCOL_SUBFUNC_DMR)            // Encapsulated DMR data frame
                                    {
                                        if (peerId != this.peerId)
                                        {
                                            //Log(LogLevel.WARNING, $"({systemName}) PEER {peerId}; routed traffic, rewriting PEER {this.peerId}");
                                            peerId = this.peerId;
                                        }

                                        // is this for our peer?
                                        if (peerId == this.peerId)
                                        {
                                            // TODO: port the mux validation logic from dvmhost:src/common/network/Network.cpp

                                            byte seqNo = message[4];
                                            uint srcId = FneUtils.Bytes3ToUInt32(message, 5);
                                            uint dstId = FneUtils.Bytes3ToUInt32(message, 8);

                                            byte bits = message[15];
                                            byte slot = (byte)(((bits & 0x80) == 0x80) ? 1 : 0);
                                            CallType callType = ((bits & 0x40) == 0x40) ? CallType.PRIVATE : CallType.GROUP;
                                            FrameType frameType = (FrameType)((bits & 0x30) >> 4);

                                            DMRDataType dataType = GetDMRDataType(bits);

                                            byte n = (byte)(bits & 0xF);
#if DEBUG
                                            if (trafficLogging)
                                                Log(LogLevel.DEBUG, $"{systemName} DMRD: SRC_PEER {peerId} SRC_ID {srcId} DST_ID {dstId} TS {slot} [STREAM ID {streamId}]");
#endif
                                            // perform any userland actions with the data
                                            FireDMRDataReceived(new DMRDataReceivedEvent(peerId, srcId, dstId, slot, callType, frameType, dataType, n, rtpHeader.Sequence, streamId, message));
                                        }
                                    }
                                    else if (fneHeader.SubFunction == Constants.NET_PROTOCOL_SUBFUNC_P25)       // Encapsulated P25 data frame
                                    {
                                        if (peerId != this.peerId)
                                        {
                                            //Log(LogLevel.WARNING, $"({systemName}) PEER {peerId}; routed traffic, rewriting PEER {this.peerId}");
                                            peerId = this.peerId;
                                        }

                                        // is this for our peer?
                                        if (peerId == this.peerId)
                                        {
                                            // TODO: port the mux validation logic from dvmhost:src/common/network/Network.cpp

                                            uint srcId = FneUtils.Bytes3ToUInt32(message, 5);
                                            uint dstId = FneUtils.Bytes3ToUInt32(message, 8);
                                            CallType callType = (message[4] == P25Defines.LC_PRIVATE) ? CallType.PRIVATE : CallType.GROUP;
                                            P25DUID duid = (P25DUID)message[22];
                                            FrameType frameType = ((duid != P25DUID.TDU) && (duid != P25DUID.TDULC)) ? FrameType.VOICE : FrameType.TERMINATOR;
#if DEBUG
                                            if (trafficLogging)
                                                Log(LogLevel.DEBUG, $"{systemName} P25D: SRC_PEER {peerId} SRC_ID {srcId} DST_ID {dstId} [STREAM ID {streamId}]");
#endif
                                            // perform any userland actions with the data
                                            FireP25DataReceived(new P25DataReceivedEvent(peerId, srcId, dstId, callType, duid, frameType, rtpHeader.Sequence, streamId, message));
                                        }
                                    }
                                    else if (fneHeader.SubFunction == Constants.NET_PROTOCOL_SUBFUNC_NXDN)      // Encapsulated NXDN data frame
                                    {
                                        if (peerId != this.peerId)
                                        {
                                            //Log(LogLevel.WARNING, $"({systemName}) PEER {peerId}; routed traffic, rewriting PEER {this.peerId}");
                                            peerId = this.peerId;
                                        }

                                        // is this for our peer?
                                        if (peerId == this.peerId)
                                        {
                                            // TODO: port the mux validation logic from dvmhost:src/common/network/Network.cpp

                                            NXDNMessageType messageType = (NXDNMessageType)message[4];
                                            uint srcId = FneUtils.Bytes3ToUInt32(message, 5);
                                            uint dstId = FneUtils.Bytes3ToUInt32(message, 8);

                                            byte bits = message[15];
                                            CallType callType = ((bits & 0x40) == 0x40) ? CallType.PRIVATE : CallType.GROUP;
                                            FrameType frameType = (messageType != NXDNMessageType.MESSAGE_TYPE_TX_REL) ? FrameType.VOICE : FrameType.TERMINATOR;
#if DEBUG
                                            if (trafficLogging)
                                                Log(LogLevel.DEBUG, $"{systemName} NXDD: SRC_PEER {peerId} SRC_ID {srcId} DST_ID {dstId} [STREAM ID {streamId}]");
#endif
                                            // perform any userland actions with the data
                                            FireNXDNDataReceived(new NXDNDataReceivedEvent(peerId, srcId, dstId, callType, messageType, frameType, rtpHeader.Sequence, streamId, message));
                                        }
                                    }
                                    else if (fneHeader.SubFunction == Constants.NET_PROTOCOL_SUBFUNC_ANALOG)    // Encapsulated Analog data frame
                                    {
                                        if (peerId != this.peerId)
                                        {
                                            //Log(LogLevel.WARNING, $"({systemName}) PEER {peerId}; routed traffic, rewriting PEER {this.peerId}");
                                            peerId = this.peerId;
                                        }

                                        // is this for our peer?
                                        if (peerId == this.peerId)
                                        {
                                            // TODO: port the mux validation logic from dvmhost:src/common/network/Network.cpp

                                            uint srcId = FneUtils.Bytes3ToUInt32(message, 5);
                                            uint dstId = FneUtils.Bytes3ToUInt32(message, 8);
                                            CallType callType = CallType.GROUP; /* analog calls cannot be private calls right now ... */
                                            AudioFrameType audioFrameType = (AudioFrameType)(message[15] & 0x0F);
                                            FrameType frameType = (audioFrameType != AudioFrameType.TERMINATOR) ? FrameType.VOICE : FrameType.TERMINATOR;
#if DEBUG
                                            if (trafficLogging)
                                                Log(LogLevel.DEBUG, $"{systemName} P25D: SRC_PEER {peerId} SRC_ID {srcId} DST_ID {dstId} [STREAM ID {streamId}]");
#endif
                                            // perform any userland actions with the data
                                            FireAnalogDataReceived(new AnalogDataReceivedEvent(peerId, srcId, dstId, callType, audioFrameType, frameType, rtpHeader.Sequence, streamId, message));
                                        }
                                    }
                                    else
                                    {
                                        Log(LogLevel.ERROR, $"({systemName}) Unknown protocol opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_MASTER:                                                 // Master
                                {
                                    if (this.peerId == peerId)
                                    {
                                        // process incoming message subfunction opcodes
                                        switch (fneHeader.SubFunction)
                                        {
                                            case Constants.NET_MASTER_SUBFUNC_WL_RID:                       // Whitelisted Radio IDs
                                            case Constants.NET_MASTER_SUBFUNC_BL_RID:                       // Blacklisted Radio IDs
                                                // ignore these
                                                break;

                                            case Constants.NET_MASTER_SUBFUNC_ACTIVE_TGS:                   // Talkgroup Active IDs
                                                {
                                                    uint len = FneUtils.ToUInt32(message, 6);
                                                    int offs = 11;
                                                    for (int i = 0; i < len; i++)
                                                    {
                                                        uint id = FneUtils.Bytes3ToUInt32(message, offs);
                                                        byte slot = (byte)(message[offs + 3] & 0x03);
                                                        bool affiliated = (message[offs + 3] & 0x40) == 0x40;
                                                        bool nonPreferred = (message[offs + 3] & 0x80) == 0x80;

                                                        // Match Host: clear-only takes precedence if both strapping bits are set.
                                                        TalkgroupStrapping strapping = (message[offs + 3] & 0x10) != 0
                                                            ? TalkgroupStrapping.ClearOnly
                                                            : (message[offs + 3] & 0x20) != 0
                                                                ? TalkgroupStrapping.EncryptedOnly
                                                                : TalkgroupStrapping.Selectable;

                                                        TalkgroupEntry entry = new TalkgroupEntry()
                                                        {
                                                            ID = id,
                                                            Slot = slot,
                                                            Affiliated = affiliated,
                                                            NonPreferred = nonPreferred,
                                                            Strapping = strapping,
                                                            Invalid = false
                                                        };

                                                        int idx = announcedTGs.FindIndex(x => x.ID == id && x.Slot == slot);
                                                        if (idx != -1)
                                                            announcedTGs[idx] = entry;
                                                        else
                                                            announcedTGs.Add(entry);

                                                        offs += 5;
                                                    }

                                                    Log(LogLevel.INFO, $"Activated {len} TGs; loaded {announcedTGs.Count} entries into talkgroup table");
                                                }
                                                break;
                                            case Constants.NET_MASTER_SUBFUNC_DEACTIVE_TGS:                 // Talkgroup Deactivated IDs
                                                {
                                                    uint len = FneUtils.ToUInt32(message, 6);
                                                    int offs = 11;
                                                    for (int i = 0; i < len; i++)
                                                    {
                                                        uint id = FneUtils.Bytes3ToUInt32(message, offs);
                                                        byte slot = message[offs + 3];

                                                        int idx = announcedTGs.FindIndex(x => x.ID == id && x.Slot == slot);
                                                        if (idx != -1)
                                                            announcedTGs[idx].Invalid = true;
                                                        else
                                                        {
                                                            TalkgroupEntry entry = new TalkgroupEntry()
                                                            {
                                                                ID = id,
                                                                Slot = slot,
                                                                Affiliated = false,
                                                                NonPreferred = false,
                                                                Invalid = true
                                                            };
                                                            announcedTGs.Add(entry);
                                                        }

                                                        offs += 5;
                                                    }

                                                    Log(LogLevel.INFO, $"Deactivated {len} TGs; loaded {announcedTGs.Count} entries into talkgroup table");
                                                }
                                                break;

                                            case Constants.NET_MASTER_SUBFUNC_HA_PARAMS:                    // HA Parameters
                                                {
                                                    lock (haLock)
                                                    {
                                                        haIPs.Clear();
                                                        currentHAIP = 0;
                                                        maxRetryCount = Constants.MAX_RETRY_HA_RECONNECT;

                                                        // always add the configured address to the HA IP list
                                                        haIPs.Add(new PeerHAIPEntry(masterEndpoint.Address.ToString(), masterEndpoint.Port));

                                                        uint len = FneUtils.ToUInt32(message, 6);
                                                        if (len > 0)
                                                            len /= Constants.HAParamsEntryLen;

                                                        int offs = 10;
                                                        for (int i = 0; i < len; i++, offs += (int)Constants.HAParamsEntryLen)
                                                        {
                                                            uint ipAddr = FneUtils.ToUInt32(message, offs + 4);
                                                            ushort port = FneUtils.ToUInt16(message, offs + 8);

                                                            IPAddress address = new IPAddress(ipAddr);
                                                            haIPs.Add(new PeerHAIPEntry(address.ToString(), port));
                                                        }

                                                        if (haIPs.Count > 1)
                                                        {
                                                            currentHAIP = 1;
                                                            Log(LogLevel.INFO, $"Loaded {haIPs.Count} HA IPs from master");
                                                        }
                                                    }
                                                }
                                                break;

                                            default:
                                                Log(LogLevel.ERROR, $"({systemName}) Unknown master opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                                break;
                                        }
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_MST_CLOSING:                                            // Master Closing (Disconnect)
                                {
                                    if (this.peerId == peerId)
                                    {
                                        info.State = ConnectionState.WAITING_LOGIN;
                                        Log(LogLevel.DEBUG, $"({systemName}) PEER {this.peerId} MSTCL received");
                                        ClearRadioAliasSyncRequests();

                                        // userland actions
                                        if (PeerDisconnected != null)
                                            PeerDisconnected(peerId);
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_PONG:                                                   // Master Ping Response
                                {
                                    if (this.peerId == peerId && info.State == ConnectionState.RUNNING)
                                    {
                                        Interlocked.Exchange(ref unansweredPings, 0);
                                        PingsAcked++;
                                        Log(LogLevel.DEBUG, $"({systemName}) PEER {this.peerId} MSTPONG received, pongs since connected {PingsAcked}");
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_INCALL_CTRL:                                            // In-Call Control
                                {
                                    if (this.peerId == peerId)
                                    {
                                        // process incoming message subfunction opcodes
                                        switch (fneHeader.SubFunction)
                                        {
                                            case Constants.NET_PROTOCOL_SUBFUNC_DMR:                        // DMR In-Call Control
                                                {
                                                    byte command = message[10];
                                                    uint dstId = FneUtils.Bytes3ToUInt32(message, 11);
                                                    byte slot = message[14];

                                                    // fire off DMR in-call callback if we have one
                                                    FireDMRInCallControl(new DMRInCallControlEvent(peerId, dstId, slot, command));
                                                }
                                                break;
                                            case Constants.NET_PROTOCOL_SUBFUNC_P25:                        // P25 In-Call Control
                                                {
                                                    byte command = message[10];
                                                    uint dstId = FneUtils.Bytes3ToUInt32(message, 11);

                                                    // fire off P25 in-call callback if we have one
                                                    FireP25InCallControl(new P25InCallControlEvent(peerId, dstId, command));
                                                }
                                                break;
                                            case Constants.NET_PROTOCOL_SUBFUNC_NXDN:                       // NXDN In-Call Control
                                                {
                                                    byte command = message[10];
                                                    uint dstId = FneUtils.Bytes3ToUInt32(message, 11);

                                                    // fire off NXDN in-call callback if we have one
                                                    FireNXDNInCallControl(new NXDNInCallControlEvent(peerId, dstId, command));
                                                }
                                                break;
                                            case Constants.NET_PROTOCOL_SUBFUNC_ANALOG:                     // Analog In-Call Control
                                                {
                                                    byte command = message[10];
                                                    uint dstId = FneUtils.Bytes3ToUInt32(message, 11);

                                                    // fire off analog in-call callback if we have one
                                                    FireAnalogInCallControl(new AnalogInCallControlEvent(peerId, dstId, command));
                                                }
                                                break;

                                            default:
                                                Log(LogLevel.ERROR, $"({systemName}) Unknown incall control opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                                break;
                                        }
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_KEY_RSP:                                               // Key Response
                                if (this.peerId == peerId)
                                {
                                    byte[] payload = message.Skip(11).ToArray();

                                    byte messageId = payload[0];

                                    if (messageId == (byte)KmmMessageType.MODIFY_KEY_CMD)
                                    {
                                        KmmModifyKey modifyKey = new KmmModifyKey();
                                        modifyKey.Decode(payload);

                                        if (modifyKey.AlgId > 0 && modifyKey.KeysetItem.Keys.Count > 0)
                                        {
                                            KeyItem firstKey = modifyKey.KeysetItem.Keys[0];
                                            Log(LogLevel.INFO, $"({systemName}) PEER {this.peerId}, master reported enc. key, algId = ${modifyKey.KeysetItem.AlgId:X2}, kID = ${firstKey.KeyId:X4}");

                                            if (modifyKey.DecryptInfoFmt == P25Defines.KMM_DECRYPT_PEER_ENC)
                                            {
                                                if (kmfPresharedKey != null)
                                                {
                                                    byte[] decryptedKey = DecryptPeerEncryptedKey(firstKey.GetKey(), kmfPresharedKey);

                                                    int keyLength = 32;
                                                    switch (modifyKey.KeysetItem.AlgId)
                                                    {
                                                        case NXDN.NXDNCrypto.Ehr:
                                                            keyLength = NXDN.NXDNCrypto.KeyBytes(NXDN.NXDNCrypto.Ehr);
                                                            break;
                                                        case P25Defines.P25_ALGO_DES:
                                                            keyLength = 8;
                                                            break;
                                                        case P25Defines.P25_ALGO_ARC4:
                                                            keyLength = 5;
                                                            break;

                                                        case P25Defines.P25_ALGO_AES:
                                                        default:
                                                            keyLength = 32;
                                                            break;
                                                    }

                                                    if (modifyKey.KeysetItem.AlgId != P25Defines.P25_ALGO_DES &&
                                                        modifyKey.KeysetItem.AlgId != P25Defines.P25_ALGO_ARC4 &&
                                                        modifyKey.KeysetItem.AlgId != NXDN.NXDNCrypto.Ehr &&
                                                        modifyKey.KeysetItem.AlgId != P25Defines.P25_ALGO_AES)
                                                        Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId}, unknown algorithm ID ${modifyKey.KeysetItem.AlgId:X2}, unable to determine key length");

                                                    try
                                                    {
                                                        // EHR occupies two bytes in the peer-encrypted 32-byte block.
                                                        // Reject malformed padding instead of silently truncating it.
                                                        if (modifyKey.KeysetItem.AlgId == NXDN.NXDNCrypto.Ehr &&
                                                            (decryptedKey.Length != 32 || decryptedKey.Skip(keyLength).Any(value => value != 0)))
                                                        {
                                                            Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId}, invalid NXDN EHR key padding; ignoring key response");
                                                            break;
                                                        }
                                                        firstKey.SetKey(decryptedKey.Take(keyLength).ToArray(), (uint)keyLength);
                                                        modifyKey.KeysetItem.KeyLength = (byte)keyLength;
                                                    }
                                                    finally
                                                    {
                                                        System.Security.Cryptography.CryptographicOperations.ZeroMemory(decryptedKey);
                                                    }
                                                }
                                                else
                                                {
                                                    Log(LogLevel.INFO, $"({systemName}) PEER {this.peerId}, received encrypted enc. key, but no preshared key available, algId = ${modifyKey.KeysetItem.AlgId:X2}, kID = ${firstKey.KeyId:X4}");
                                                    break;
                                                }
                                            }
                                        }

                                        FireKeyResponse(new KeyResponseEvent(messageId, modifyKey, message));
                                    }
                                    else
                                    {
                                        Log(LogLevel.WARNING, $"Unknown KEY_RSP Message ID: {messageId}");
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_ACK:                                                    // Repeater ACK
                                {
                                    if (info.State == ConnectionState.WAITING_LOGIN)                        // Repeater Login
                                    {
                                        uint salt = FneUtils.ToUInt32(message, 6);
                                        Log(LogLevel.INFO, $"({systemName}) PEER {this.peerId} login ACK received with ID {salt}");

                                        info.Salt = salt;

                                        // calculate our own hash
                                        byte[] inBuf = new byte[4 + Passphrase.Length];
                                        FneUtils.WriteBytes(info.Salt, ref inBuf, 0);
                                        FneUtils.StringToBytes(Passphrase, inBuf, 4, Passphrase.Length);
                                        byte[] calcHash = FneUtils.sha256_hash(inBuf);

                                        // send message to master
                                        byte[] res = new byte[calcHash.Length + 8];
                                        FneUtils.StringToBytes(Constants.TAG_REPEATER_AUTH, res, 0, 4);
                                        FneUtils.WriteBytes(peerId, ref res, 4);
                                        Buffer.BlockCopy(calcHash, 0, res, 8, calcHash.Length);
                                        SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_RPTK), res);

                                        info.State = ConnectionState.WAITING_AUTHORISATION;
                                    }
                                    else if (info.State == ConnectionState.WAITING_AUTHORISATION)           // Repeater Authorization
                                    {
                                        if (this.peerId == peerId)
                                        {
                                            string json = string.Empty;
                                            using (MemoryStream stream = new MemoryStream())
                                            {
                                                using (Utf8JsonWriter jsonWriter = new Utf8JsonWriter(stream))
                                                {
                                                    jsonWriter.WriteStartObject();

                                                    // identity
                                                    jsonWriter.WriteString("identity", info.Details.Identity);
                                                    jsonWriter.WriteNumber("rxFrequency", info.Details.RxFrequency);
                                                    jsonWriter.WriteNumber("txFrequency", info.Details.TxFrequency);

                                                    // system info
                                                    {
                                                        jsonWriter.WritePropertyName("info");
                                                        jsonWriter.WriteStartObject();

                                                        jsonWriter.WriteNumber("latitude", info.Details.Latitude);
                                                        jsonWriter.WriteNumber("longitude", info.Details.Longitude);
                                                        jsonWriter.WriteNumber("height", info.Details.Height);
                                                        jsonWriter.WriteString("location", info.Details.Location);

                                                        jsonWriter.WriteEndObject();
                                                    }

                                                    // channel data
                                                    {
                                                        jsonWriter.WritePropertyName("channel");
                                                        jsonWriter.WriteStartObject();

                                                        jsonWriter.WriteNumber("txPower", info.Details.TxPower);
                                                        jsonWriter.WriteNumber("txOffsetMhz", (double)info.Details.TxOffsetMhz);
                                                        jsonWriter.WriteNumber("chBandwidthKhz", (double)info.Details.ChBandwidthKhz);
                                                        jsonWriter.WriteNumber("channelId", info.Details.ChannelID);
                                                        jsonWriter.WriteNumber("channelNo", info.Details.ChannelNo);

                                                        jsonWriter.WriteEndObject();
                                                    }

                                                    // RCON
                                                    {
                                                        jsonWriter.WritePropertyName("rcon");
                                                        jsonWriter.WriteStartObject();

                                                        jsonWriter.WriteString("password", info.Details.Password);
                                                        jsonWriter.WriteNumber("port", info.Details.Port);

                                                        jsonWriter.WriteEndObject();
                                                    }

                                                    // peer class
                                                    {
                                                        jsonWriter.WriteNumber("peerClass", (int)info.Details.PeerClass);

                                                        if (info.Details.PeerClass == PeerConnectionClass.PEER_CONN_CLASS_NEIGHBOR && info.Details.MasterPeerId != 0)
                                                            jsonWriter.WriteNumber("masterPeerId", info.Details.MasterPeerId);

                                                        /*
                                                        ** [deprecated] bryanb: this shit will need to be removed for R05A06 core
                                                        */
                                                        jsonWriter.WriteBoolean("externalPeer", info.Details.ExternalPeer);
                                                        jsonWriter.WriteBoolean("conventionalPeer", info.Details.ConventionalPeer);
                                                        jsonWriter.WriteBoolean("sysView", info.Details.SysView);
                                                    }

                                                    jsonWriter.WriteString("software", info.Details.Software);

                                                    jsonWriter.WriteEndObject();
                                                }

                                                json = Encoding.UTF8.GetString(stream.ToArray());
                                            }

                                            // send message to master
                                            byte[] res = new byte[json.Length + 8];
                                            FneUtils.StringToBytes(Constants.TAG_REPEATER_CONFIG, res, 0, 4);
                                            FneUtils.WriteBytes(peerId, ref res, 4);
                                            FneUtils.StringToBytes(json, res, 8, json.Length);
                                            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_RPTC), res);

                                            info.State = ConnectionState.WAITING_CONFIG;
                                        }
                                        else
                                        {
                                            info.State = ConnectionState.WAITING_LOGIN;
                                            Log(LogLevel.ERROR, $"({systemName}) PEER {this.peerId} master ACK contained wrong ID - connection reset");
                                        }
                                    }
                                    else if (info.State == ConnectionState.WAITING_CONFIG)                  // Repeater Configuration
                                    {
                                        if (this.peerId == peerId)
                                        {
                                            Interlocked.Exchange(ref unansweredPings, 0);
                                            info.State = ConnectionState.RUNNING;
                                            Log(LogLevel.INFO, $"({systemName}) PEER {this.peerId} connection to MASTER completed");

                                            this.streamId = 0;
                                            lock (haLock)
                                            {
                                                retryCount = 0; // reset retry count
                                            }

                                            // userland actions
                                            FirePeerConnected(new PeerConnectedEvent(peerId, info));
                                        }
                                        else
                                        {
                                            info.State = ConnectionState.WAITING_LOGIN;
                                            Log(LogLevel.ERROR, $"({systemName}) PEER {this.peerId} master ACK contained wrong ID - connection reset");
                                        }
                                    }
                                }
                                break;
                            case Constants.NET_FUNC_NAK:                                                    // Master NAK
                                {
                                    if (this.peerId == peerId)
                                    {
                                        // DVM 3.6 adds support to respond with a NAK reason, as such we just check if the NAK response is greater
                                        // then 10 bytes and process the reason value
                                        ConnectionMSTNAK reason = ConnectionMSTNAK.INVALID;
                                        if (message.Length > 10)
                                        {
                                            reason = (ConnectionMSTNAK)FneUtils.ToUInt16(message, 10);
                                            switch (reason)
                                            {
                                                case ConnectionMSTNAK.MODE_NOT_ENABLED:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; digital mode not enabled on FNE");
                                                    break;
                                                case ConnectionMSTNAK.ILLEGAL_PACKET:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; illegal/unknown packet");
                                                    break;
                                                case ConnectionMSTNAK.FNE_UNAUTHORIZED:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; unauthorized");
                                                    break;
                                                case ConnectionMSTNAK.BAD_CONN_STATE:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; bad connection state");
                                                    break;
                                                case ConnectionMSTNAK.INVALID_CONFIG_DATA:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; invalid configuration data");
                                                    break;
                                                case ConnectionMSTNAK.FNE_MAX_CONN:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; FNE has reached maximum permitted connections");
                                                    break;
                                                case ConnectionMSTNAK.PEER_RESET:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; FNE demanded connection reset");
                                                    break;
                                                case ConnectionMSTNAK.PEER_ACL:
                                                    Log(LogLevel.ERROR, $"({systemName}) PEER {this.peerId} master NAK; ACL rejection, network disabled");
                                                    info.State = ConnectionState.WAITING_LOGIN;
                                                    Stop();
                                                    break;

                                                case ConnectionMSTNAK.GENERAL_FAILURE:
                                                default:
                                                    Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; general failure");
                                                    break;
                                            }
                                        }

                                        if (info.State == ConnectionState.RUNNING && (reason == ConnectionMSTNAK.FNE_MAX_CONN))
                                        {
                                            Log(LogLevel.WARNING, $"({systemName}) PEER {this.peerId} master NAK; attemping to relogin");

                                            // reset states
                                            PingsSent = 0;
                                            PingsAcked = 0;
                                            info.State = ConnectionState.WAITING_LOGIN;
                                            ClearRadioAliasSyncRequests();
                                        }
                                        else
                                        {
                                            Log(LogLevel.ERROR, $"({systemName}) PEER {this.peerId} master NAK; network reconnect");

                                            // reset states
                                            PingsSent = 0;
                                            PingsAcked = 0;
                                            info.State = ConnectionState.WAITING_LOGIN;
                                            ClearRadioAliasSyncRequests();
                                            break;
                                        }
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_TRANSFER when fneHeader.SubFunction == Constants.NET_TRANSFER_SUBFUNC_PATCH_STATUS:
                                HandlePatchStatusMessage(message);
                                break;

                            default:
                                // are we handling anything else with a user handler?
                                if (UserPacketHandler != null)
                                {
                                    UserPacketHandler(frame, peerId, streamId, rtpHeader, fneHeader, message);
                                    break;
                                }

                                Log(LogLevel.ERROR, $"({systemName}) Unknown opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                break;
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    Log(LogLevel.ERROR, $"({systemName}) Not connected or lost connection to {masterEndpoint}; reconnecting...");
                    RotateMasterEndpont();

                    // reset states
                    PingsSent = 0;
                    PingsAcked = 0;
                    info.State = ConnectionState.WAITING_LOGIN;

                    TryReconnect(clientTraffic, masterEndpoint);
                }
                catch (SocketException se)
                {
                    // what kind of socket error do we have?
                    switch (se.SocketErrorCode)
                    {
                        case SocketError.NotConnected:
                        case SocketError.ConnectionReset:
                        case SocketError.ConnectionAborted:
                        case SocketError.ConnectionRefused:
                        // network lost (interface down, route lost, address changed); reconnect rather than abort
                        case SocketError.NetworkDown:
                        case SocketError.NetworkUnreachable:
                        case SocketError.NetworkReset:
                        case SocketError.HostDown:
                        case SocketError.HostUnreachable:
                        case SocketError.AddressNotAvailable:
                        case SocketError.TimedOut:
                            Log(LogLevel.ERROR, $"({systemName}) Not connected or lost connection to {masterEndpoint}; reconnecting...");
                            RotateMasterEndpont();

                            // reset states
                            PingsSent = 0;
                            PingsAcked = 0;
                            info.State = ConnectionState.WAITING_LOGIN;

                            TryReconnect(clientTraffic, masterEndpoint);
                            break;
                        default:
                            Log(LogLevel.FATAL, $"({systemName}) SOCKET ERROR: {se.SocketErrorCode}; {se.Message}");
                            break;
                    }
                }

                if (ct.IsCancellationRequested)
                    abortListening = true;
            }
        }


        /// <summary>
        /// Internal UDP listen metadata routine.
        /// </summary>
        private async void ListenMetadata()
        {
            CancellationToken ct = listenMetadataCancelToken.Token;
            ct.ThrowIfCancellationRequested();

            while (!abortListening)
            {
                try
                {
                    UdpFrame frame = await clientMetadata.Receive();
                    if (RawPacketTrace)
                        Log(LogLevel.DEBUG, $"Metadata Network Received (from {frame.Endpoint}) -- {FneUtils.HexDump(frame.Message, 0)}");

                    // decode RTP frame
                    if (frame.Message.Length <= 0)
                        continue;

                    RtpHeader rtpHeader;
                    RtpFNEHeader fneHeader;
                    int messageLength = 0;
                    byte[] message = ReadFrame(frame, out messageLength, out rtpHeader, out fneHeader);
                    if (message == null)
                    {
                        Log(LogLevel.ERROR, $"({systemName}) Malformed packet (from {frame.Endpoint}); failed to decode RTP frame");
                        continue;
                    }

                    if (message.Length < 1)
                    {
                        Log(LogLevel.WARNING, $"({systemName}) Malformed packet (from {frame.Endpoint}) -- {FneUtils.HexDump(message, 0)}");
                        continue;
                    }

                    // validate frame endpoint (traffic or metadata channel)
                    if (frame.Endpoint.ToString() == metadataEndpoint.ToString())
                    {
                        uint peerId = fneHeader.PeerID;

                        if (HandleRadioAliasSyncFrame(peerId, fneHeader.StreamID, fneHeader.Function, message))
                            continue;

                        if (streamId != fneHeader.StreamID)
                            pktSeq(true);

                        // update current peer stream ID
                        streamId = fneHeader.StreamID;

                        // see if the peer is defining its own frame handler, if it is try to handle the frame there
                        if (NetworkFrameHandler != null)
                        {
                            if (NetworkFrameHandler(frame, peerId, streamId))
                                continue;
                        }

                        // process incoming message frame opcodes
                        switch (fneHeader.Function)
                        {
                            case Constants.NET_FUNC_KEYS_INVENTORY:
                                {
                                    if (this.peerId == peerId)
                                    {
                                        PacketBuffer packetBuffer;
                                        lock (keyInventoryLock)
                                        {
                                            if (!keyInventoryPackets.TryGetValue(streamId, out packetBuffer))
                                            {
                                                packetBuffer = new PacketBuffer(true, "Remote EKC, Key Inventory");
                                                keyInventoryPackets[streamId] = packetBuffer;
                                            }
                                        }

                                        try
                                        {
                                            if (packetBuffer.Decode(message, out byte[] payload, out uint payloadLength))
                                            {
                                                if (payload != null && payloadLength > 0)
                                                    FireKeyInventory(new KeyInventoryEvent(peerId, streamId, payload, payloadLength));

                                                lock (keyInventoryLock)
                                                {
                                                    packetBuffer.Clear();
                                                    keyInventoryPackets.Remove(streamId);
                                                }
                                            }
                                        }
                                        catch (Exception ex)
                                        {
                                            Log(LogLevel.ERROR, $"({systemName}) KEYS_INVENTORY stream {streamId} decode failure: {ex.Message}");
                                            lock (keyInventoryLock)
                                            {
                                                packetBuffer.Clear();
                                                keyInventoryPackets.Remove(streamId);
                                            }
                                        }
                                    }
                                }
                                break;

                            case Constants.NET_FUNC_TRANSFER:
                                if (fneHeader.SubFunction == Constants.NET_TRANSFER_SUBFUNC_PATCH_STATUS)
                                {
                                    HandlePatchStatusMessage(message);
                                    break;
                                }

                                if (UserPacketHandler != null)
                                {
                                    UserPacketHandler(frame, peerId, streamId, rtpHeader, fneHeader, message);
                                    break;
                                }

                                Log(LogLevel.ERROR, $"({systemName}) Unknown opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                break;

                            default:
                                // are we handling anything else with a user handler?
                                if (UserPacketHandler != null)
                                {
                                    UserPacketHandler(frame, peerId, streamId, rtpHeader, fneHeader, message);
                                    break;
                                }

                                Log(LogLevel.ERROR, $"({systemName}) Unknown opcode {fneHeader.Function.ToString("X2")} / {fneHeader.SubFunction.ToString("X2")} -- {FneUtils.HexDump(message, 0)}");
                                break;
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    Log(LogLevel.WARNING, $"({systemName}) Metadata receiver entered invalid state; reconnecting metadata socket to {metadataEndpoint}");
                    TryReconnect(clientMetadata, metadataEndpoint);
                }
                catch (SocketException se)
                {
                    // what kind of socket error do we have?
                    switch (se.SocketErrorCode)
                    {
                        case SocketError.NotConnected:
                        case SocketError.ConnectionReset:
                        case SocketError.ConnectionAborted:
                        case SocketError.ConnectionRefused:
                        // network lost (interface down, route lost, address changed); reconnect rather than abort
                        case SocketError.NetworkDown:
                        case SocketError.NetworkUnreachable:
                        case SocketError.NetworkReset:
                        case SocketError.HostDown:
                        case SocketError.HostUnreachable:
                        case SocketError.AddressNotAvailable:
                        case SocketError.TimedOut:
                            Log(LogLevel.WARNING, $"({systemName}) Metadata socket error {se.SocketErrorCode}; reconnecting metadata socket to {metadataEndpoint}");
                            TryReconnect(clientMetadata, metadataEndpoint);
                            break;
                        default:
                            Log(LogLevel.FATAL, $"({systemName}) SOCKET ERROR: {se.SocketErrorCode}; {se.Message}");
                            break;
                    }
                }

                if (ct.IsCancellationRequested)
                    abortListening = true;
            }
        }

        /// <summary>
        /// Internal maintainence routine.
        /// </summary>
        private async void Maintainence()
        {
            CancellationToken ct = maintainenceCancelToken.Token;
            while (!abortListening)
            {
                try
                {
                    // if we're not connected, zero out the connection stats and send a login request to the master
                    if (info.State == ConnectionState.WAITING_LOGIN)
                    {
                        ClearRadioAliasSyncRequests();
                        // reset states
                        PingsSent = 0;
                        PingsAcked = 0;
                        info.State = ConnectionState.WAITING_LOGIN;

                        this.streamId = CreateStreamID();

                        // send message to master
                        byte[] res = new byte[8];
                        FneUtils.StringToBytes(Constants.TAG_REPEATER_LOGIN, res, 0, 4);
                        FneUtils.WriteBytes(peerId, ref res, 4);
                        SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_RPTL), res);

                        Log(LogLevel.INFO, $"({systemName}) Sending login request to MASTER {masterEndpoint}");
                    }

                    // Count only completed intervals. Arm before sending so even an immediate
                    // PONG on the receive thread clears this ping as well as earlier misses.
                    if (info.State == ConnectionState.RUNNING)
                    {
                        int missed = Interlocked.Increment(ref unansweredPings) - 1;
                        if (missed > MAX_MISSED_PEER_PINGS)
                        {
                            Log(LogLevel.WARNING, $"({systemName}) PEER {peerId} reconnecting to {masterEndpoint}: " +
                                $"{missed} consecutive unanswered ping intervals ({PingTime}s each, sent={PingsSent}, acked={PingsAcked})");
                            RotateMasterEndpont();

                            // reset states
                            PingsSent = 0;
                            PingsAcked = 0;
                            info.State = ConnectionState.WAITING_LOGIN;

                            TryReconnect(clientTraffic, masterEndpoint);
                        }
                        else
                        {
                            // send message to master
                            byte[] res = new byte[1];
                            SendMasterTraffic(CreateOpcode(Constants.NET_FUNC_PING), res, Constants.RtpCallEndSeq);

                            PingsSent++;
                            Log(LogLevel.DEBUG, $"({systemName}) RPTPING sent to MASTER {masterEndpoint}; pings since connected {PingsSent}");
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    Log(LogLevel.ERROR, $"({systemName}) Not connected or lost connection to {masterEndpoint}; reconnecting...");
                    RotateMasterEndpont();

                    // reset states
                    PingsSent = 0;
                    PingsAcked = 0;
                    info.State = ConnectionState.WAITING_LOGIN;

                    TryReconnect(clientTraffic, masterEndpoint);
                }
                catch (SocketException se)
                {
                    // what kind of socket error do we have?
                    switch (se.SocketErrorCode)
                    {
                        case SocketError.NotConnected:
                        case SocketError.ConnectionReset:
                        case SocketError.ConnectionAborted:
                        case SocketError.ConnectionRefused:
                        // network lost (interface down, route lost, address changed); reconnect rather than abort
                        case SocketError.NetworkDown:
                        case SocketError.NetworkUnreachable:
                        case SocketError.NetworkReset:
                        case SocketError.HostDown:
                        case SocketError.HostUnreachable:
                        case SocketError.AddressNotAvailable:
                        case SocketError.TimedOut:
                            Log(LogLevel.ERROR, $"({systemName}) Not connected or lost connection to {masterEndpoint}; reconnecting...");
                            RotateMasterEndpont();

                            // reset states
                            PingsSent = 0;
                            PingsAcked = 0;
                            info.State = ConnectionState.WAITING_LOGIN;

                            TryReconnect(clientTraffic, masterEndpoint);
                            break;
                        default:
                            Log(LogLevel.FATAL, $"({systemName}) SOCKET ERROR: {se.SocketErrorCode}; {se.Message}");
                            abortListening = true;
                            break;
                    }
                }

                try
                {
                    await Task.Delay(PingTime * 1000, ct);
                }
                catch (TaskCanceledException) { /* stub */ }
            }
        }
    } // public class FnePeer
} // namespace fnecore

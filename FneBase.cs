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
*
*/

using System;
using System.Net;
using System.Security.Cryptography;

using fnecore.DMR;
using fnecore.P25;
using fnecore.NXDN;
using fnecore.Analog;
using fnecore.EDAC;
using fnecore.P25.KMM;

namespace fnecore
{
    /// <summary>
    /// Structure containing detailed information about a connected peer.
    /// </summary>
    public class PeerDetails
    {
        /// <summary>
        /// Identity
        /// </summary>
        public string Identity;
        /// <summary>
        /// Receive Frequency
        /// </summary>
        public uint RxFrequency;
        /// <summary>
        /// Transmit Frequency
        /// </summary>
        public uint TxFrequency;

        /// <summary>
        /// Software Identifier
        /// </summary>
        public string Software;

        /*
        ** System Information
        */
        /// <summary>
        /// Latitude
        /// </summary>
        public double Latitude;
        /// <summary>
        /// Longitude
        /// </summary>
        public double Longitude;
        /// <summary>
        /// Height
        /// </summary>
        public int Height;
        /// <summary>
        /// Location
        /// </summary>
        public string Location;

        /*
        ** Channel Data
        */
        /// <summary>
        /// Transmit Offset (Mhz)
        /// </summary>
        public float TxOffsetMhz;
        /// <summary>
        /// Channel Bandwidth (Khz)
        /// </summary>
        public float ChBandwidthKhz;
        /// <summary>
        /// Channel ID
        /// </summary>
        public byte ChannelID;
        /// <summary>
        /// Channel Number
        /// </summary>
        public uint ChannelNo;
        /// <summary>
        /// Transmit Power
        /// </summary>
        public uint TxPower;

        /*
        ** REST API
        */
        /// <summary>
        /// REST API Password
        /// </summary>
        public string Password;
        /// <summary>
        /// REST API Port
        /// </summary>
        public int Port;

        /// <summary>
        /// Peer Connection Class
        /// </summary>
        public PeerConnectionClass PeerClass = PeerConnectionClass.PEER_CONN_CLASS_STANDARD;

        /// <summary>
        /// Local FNE master peer ID advertised by neighbor peers, not the outgoing connection's peer ID.
        /// Zero leaves the field omitted so the receiving FNE retains its legacy fallback.
        /// Ignored for other peer classes.
        /// </summary>
        public uint MasterPeerId = 0;

        /*
        ** [deprecated] bryanb: this shit will need to be removed for R05A06 core
        */

        /// <summary>
        /// Exteral Peer [DEPRECATED]
        /// </summary>
        public bool ExternalPeer;
        /// <summary>
        /// Conventional Peer [DEPRECATED]
        /// </summary>
        public bool ConventionalPeer;
        /// <summary>
        /// System View [DEPRECATED]
        /// </summary>
        public bool SysView;

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="PeerDetails"/> class.
        /// </summary>
        public PeerDetails()
        {
            /* stub */
        }
    } // public class PeerDetails

    /// <summary>
    /// Structure containing information about a connected peer.
    /// </summary>
    public class PeerInformation
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerID;

        /// <summary>
        /// Stream ID
        /// </summary>
        public uint StreamID;

        /// <summary>
        /// RTP Packet Sequence
        /// </summary>
        public ushort PacketSequence;
        /// <summary>
        /// Next expected RTP Packet Sequence
        /// </summary>
        public ushort NextPacketSequence;

        /// <summary>
        /// Peer IP EndPoint
        /// </summary>
        public IPEndPoint EndPoint;

        /// <summary>
        /// Salt value used for authentication.
        /// </summary>
        public uint Salt;

        /// <summary>
        /// Connection State
        /// </summary>
        public ConnectionState State;

        /// <summary>
        /// Number of pings received.
        /// </summary>
        public int PingsReceived;
        /// <summary>
        /// Date/Time of last ping.
        /// </summary>
        public DateTime LastPing;

        /// <summary>
        /// Peer Details Structure
        /// </summary>
        public PeerDetails Details = null;

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="PeerInformation"/> class.
        /// </summary>
        public PeerInformation()
        {
            Details = new PeerDetails();
        }
    } // public class PeerInformation

    /// <summary>
    /// Transmit encryption policy announced by the FNE master for a talkgroup.
    /// </summary>
    public enum TalkgroupStrapping : byte
    {
        /// <summary>Clear and encrypted traffic are permitted.</summary>
        Selectable = 0,
        /// <summary>Only encrypted traffic is permitted.</summary>
        EncryptedOnly = 1,
        /// <summary>Only clear traffic is permitted.</summary>
        ClearOnly = 2
    }

    /// <summary>
    /// Represents a talkgroup as announced from the FNE master.
    /// </summary>
    public class TalkgroupEntry
    {
        /// <summary>
        /// Talkgroup ID.
        /// </summary>
        public uint ID;
        /// <summary>
        /// Slot Number.
        /// </summary>
        public byte Slot;

        /// <summary>
        /// Encryption policy. Defaults to selectable when the master supplies neither strapping flag.
        /// </summary>
        public TalkgroupStrapping Strapping;

        /// <summary>
        /// 
        /// </summary>
        public bool Affiliated;
        /// <summary>
        /// 
        /// </summary>
        public bool NonPreferred;

        /// <summary>
        /// 
        /// </summary>
        public bool Invalid;
    } // public class TalkgroupEntry

    /// <summary>
    /// Represents high availiability IP address data.
    /// </summary>
    public class PeerHAIPEntry
    {
        /// <summary>
        /// IP Address
        /// </summary>
        public string Address;
        /// <summary>
        /// Port Number
        /// </summary>
        public int Port;

        /// <summary>
        /// 
        /// </summary>
        public IPEndPoint EndPoint;

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="PeerHAIPEntry"/> class.
        /// </summary>
        public PeerHAIPEntry()
        {
            Address = "127.0.0.1";
            Port = 62031; // this should be a constant not a magic number -- but I digress
            EndPoint = new IPEndPoint(IPAddress.Parse(Address), Port);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="PeerHAIPEntry"/> class.
        /// </summary>
        /// <param name="address">IP Address</param>
        /// <param name="port">Port number</param>
        public PeerHAIPEntry(string address, int port)
        {
            Address = address;
            Port = port;
            EndPoint = new IPEndPoint(IPAddress.Parse(Address), Port);
        }
    } // public class PeerHAIPEntry

    /// <summary>
    /// Callback used to validate incoming DMR data.
    /// </summary>
    /// <param name="peerId">Peer ID</param>
    /// <param name="srcId">Source Address</param>
    /// <param name="dstId">Destination Address</param>
    /// <param name="slot">Slot Number</param>
    /// <param name="callType">Call Type (Group or Private)</param>
    /// <param name="frameType">Frame Type</param>
    /// <param name="dataType">DMR Data Type</param>
    /// <param name="streamId">Stream ID</param>
    /// <param name="message">Raw message data</param>
    /// <returns>True, if data stream is valid, otherwise false.</returns>
    public delegate bool DMRDataValidate(uint peerId, uint srcId, uint dstId, byte slot, CallType callType, FrameType frameType, DMRDataType dataType, uint streamId, byte[] message);
    /// <summary>
    /// Event used to process incoming DMR data.
    /// </summary>
    public class DMRDataReceivedEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Source Address
        /// </summary>
        public uint SrcId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// Slot Number
        /// </summary>
        public byte Slot { get; }
        /// <summary>
        /// Call Type (Group or Private)
        /// </summary>
        public CallType CallType { get; }
        /// <summary>
        /// Frame Type
        /// </summary>
        public FrameType FrameType { get; }
        /// <summary>
        /// DMR Data Type
        /// </summary>
        public DMRDataType DataType { get; }
        /// <summary>
        /// 
        /// </summary>
        public byte n { get; }
        /// <summary>
        /// RTP Packet Sequence
        /// </summary>
        public ushort PacketSequence { get; }
        /// <summary>
        /// Stream ID
        /// </summary>
        public uint StreamId { get; }
        /// <summary>
        /// Raw message data
        /// </summary>
        public byte[] Data { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="DMRDataReceivedEvent"/> class.
        /// </summary>
        private DMRDataReceivedEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DMRDataReceivedEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="srcId">Source Address</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="slot">Slot Number</param>
        /// <param name="callType">Call Type (Group or Private)</param>
        /// <param name="frameType">Frame Type</param>
        /// <param name="dataType">DMR Data Type</param>
        /// <param name="n"></param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId">Stream ID</param>
        /// <param name="data">Raw message data</param>
        public DMRDataReceivedEvent(uint peerId, uint srcId, uint dstId, byte slot, CallType callType, FrameType frameType, DMRDataType dataType, byte n, ushort pktSeq, uint streamId, byte[] data) : base()
        {
            this.PeerId = peerId;
            this.SrcId = srcId;
            this.DstId = dstId;
            this.Slot = slot;
            this.CallType = callType;
            this.FrameType = frameType;
            this.DataType = dataType;
            this.n = n;
            this.PacketSequence = pktSeq;
            this.StreamId = streamId;

            this.Data = new byte[data.Length];
            Buffer.BlockCopy(data, 0, Data, 0, data.Length);
        }
    } // public class DMRDataReceivedEvent : EventArgs
    /// <summary>
    /// Event used to process incoming DMR In-Call control data.
    /// </summary>
    public class DMRInCallControlEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// Slot Number
        /// </summary>
        public byte Slot { get; }
        /// <summary>
        /// In-Call Control Command
        /// </summary>
        public byte Command { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="DMRInCallControlEvent"/> class.
        /// </summary>
        private DMRInCallControlEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DMRInCallControlEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="slot">Slot Number</param>
        /// <param name="command">In-Call Command</param>
        public DMRInCallControlEvent(uint peerId, uint dstId, byte slot, byte command) : base()
        {
            this.PeerId = peerId;
            this.DstId = dstId;
            this.Slot = slot;
            this.Command = command;
        }
    } // public class DMRDataReceivedEvent : EventArgs

    /// <summary>
    /// Callback used to validate incoming P25 data.
    /// </summary>
    /// <param name="peerId">Peer ID</param>
    /// <param name="srcId">Source Address</param>
    /// <param name="dstId">Destination Address</param>
    /// <param name="callType">Call Type (Group or Private)</param>
    /// <param name="duid">P25 DUID</param>
    /// <param name="frameType">Frame Type</param>
    /// <param name="streamId">Stream ID</param>
    /// <param name="message">Raw message data</param>
    /// <returns>True, if data stream is valid, otherwise false.</returns>
    public delegate bool P25DataValidate(uint peerId, uint srcId, uint dstId, CallType callType, P25DUID duid, FrameType frameType, uint streamId, byte[] message);
    /// <summary>
    /// Event used to process incoming P25 data.
    /// </summary>
    public class P25DataReceivedEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Source Address
        /// </summary>
        public uint SrcId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// Call Type (Group or Private)
        /// </summary>
        public CallType CallType { get; }
        /// <summary>
        /// P25 DUID
        /// </summary>
        public P25DUID DUID { get; }
        /// <summary>
        /// Frame Type
        /// </summary>
        public FrameType FrameType { get; }
        /// <summary>
        /// RTP Packet Sequence
        /// </summary>
        public ushort PacketSequence { get; }
        /// <summary>
        /// Stream ID
        /// </summary>
        public uint StreamId { get; }
        /// <summary>
        /// Raw message data
        /// </summary>
        public byte[] Data { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="P25DataReceivedEvent"/> class.
        /// </summary>
        private P25DataReceivedEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="P25DataPreprocessEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="srcId">Source Address</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="callType">Call Type (Group or Private)</param>
        /// <param name="duid">P25 DUID</param>
        /// <param name="frameType">Frame Type</param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId">Stream ID</param>
        /// <param name="data">Raw message data</param>
        public P25DataReceivedEvent(uint peerId, uint srcId, uint dstId, CallType callType, P25DUID duid, FrameType frameType, ushort pktSeq, uint streamId, byte[] data) : base()
        {
            this.PeerId = peerId;
            this.SrcId = srcId;
            this.DstId = dstId;
            this.CallType = callType;
            this.DUID = duid;
            this.FrameType = frameType;
            this.PacketSequence = pktSeq;
            this.StreamId = streamId;

            this.Data = new byte[data.Length];
            Buffer.BlockCopy(data, 0, Data, 0, data.Length);
        }
    } // public class P25DataReceivedEvent : EventArgs
    /// <summary>
    /// Event used to process incoming P25 In-Call control data.
    /// </summary>
    public class P25InCallControlEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// In-Call Control Command
        /// </summary>
        public byte Command { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="P25InCallControlEvent"/> class.
        /// </summary>
        private P25InCallControlEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="P25InCallControlEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="command">In-Call Command</param>
        public P25InCallControlEvent(uint peerId, uint dstId, byte command) : base()
        {
            this.PeerId = peerId;
            this.DstId = dstId;
            this.Command = command;
        }
    } // public class P25InCallControlEvent : EventArgs

    /// <summary>
    /// Callback used to validate incoming NXDN data.
    /// </summary>
    /// <param name="peerId">Peer ID</param>
    /// <param name="srcId">Source Address</param>
    /// <param name="dstId">Destination Address</param>
    /// <param name="callType">Call Type (Group or Private)</param>
    /// <param name="messageType">NXDN Message Type</param>
    /// <param name="frameType">Frame Type</param>
    /// <param name="streamId">Stream ID</param>
    /// <param name="message">Raw message data</param>
    /// <returns>True, if data stream is valid, otherwise false.</returns>
    public delegate bool NXDNDataValidate(uint peerId, uint srcId, uint dstId, CallType callType, NXDNMessageType messageType, FrameType frameType, uint streamId, byte[] message);
    /// <summary>
    /// Event used to process incoming NXDN data.
    /// </summary>
    public class NXDNDataReceivedEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Source Address
        /// </summary>
        public uint SrcId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// Call Type (Group or Private)
        /// </summary>
        public CallType CallType { get; }
        /// <summary>
        /// NXDN Message Type
        /// </summary>
        public NXDNMessageType MessageType { get; }
        /// <summary>
        /// Frame Type
        /// </summary>
        public FrameType FrameType { get; }
        /// <summary>
        /// RTP Packet Sequence
        /// </summary>
        public ushort PacketSequence { get; }
        /// <summary>
        /// Stream ID
        /// </summary>
        public uint StreamId { get; }
        /// <summary>
        /// Raw message data
        /// </summary>
        public byte[] Data { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="NXDNDataReceivedEvent"/> class.
        /// </summary>
        private NXDNDataReceivedEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NXDNDataReceivedEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="srcId">Source Address</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="callType">Call Type (Group or Private)</param>
        /// <param name="messageType">NXDN Message Type</param>
        /// <param name="frameType">Frame Type</param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId">Stream ID</param>
        /// <param name="data">Raw message data</param>
        public NXDNDataReceivedEvent(uint peerId, uint srcId, uint dstId, CallType callType, NXDNMessageType messageType, FrameType frameType, ushort pktSeq, uint streamId, byte[] data) : base()
        {
            this.PeerId = peerId;
            this.SrcId = srcId;
            this.DstId = dstId;
            this.CallType = callType;
            this.MessageType = messageType;
            this.FrameType = frameType;
            this.PacketSequence = pktSeq;
            this.StreamId = streamId;

            this.Data = new byte[data.Length];
            Buffer.BlockCopy(data, 0, Data, 0, data.Length);
        }
    } // public class NXDNDataReceivedEvent : EventArgs
    /// <summary>
    /// Event used to process incoming NXDN In-Call control data.
    /// </summary>
    public class NXDNInCallControlEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// In-Call Control Command
        /// </summary>
        public byte Command { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="NXDNInCallControlEvent"/> class.
        /// </summary>
        private NXDNInCallControlEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NXDNInCallControlEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="command">In-Call Command</param>
        public NXDNInCallControlEvent(uint peerId, uint dstId, byte command) : base()
        {
            this.PeerId = peerId;
            this.DstId = dstId;
            this.Command = command;
        }
    } // public class NXDNInCallControlEvent : EventArgs

    /// <summary>
    /// Callback used to validate incoming analog data.
    /// </summary>
    /// <param name="peerId">Peer ID</param>
    /// <param name="srcId">Source Address</param>
    /// <param name="dstId">Destination Address</param>
    /// <param name="callType">Call Type (Group or Private)</param>
    /// <param name="audioFrameType">Analog Audio Frame Type</param>
    /// <param name="frameType">Frame Type</param>
    /// <param name="streamId">Stream ID</param>
    /// <param name="message">Raw message data</param>
    /// <returns>True, if data stream is valid, otherwise false.</returns>
    public delegate bool AnalogDataValidate(uint peerId, uint srcId, uint dstId, CallType callType, AudioFrameType audioFrameType, FrameType frameType, uint streamId, byte[] message);
    /// <summary>
    /// Event used to process incoming analog data.
    /// </summary>
    public class AnalogDataReceivedEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Source Address
        /// </summary>
        public uint SrcId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// Call Type (Group or Private)
        /// </summary>
        public CallType CallType { get; }
        /// <summary>
        /// Audio Frame Type
        /// </summary>
        public AudioFrameType AudioFrameType { get; }
        /// <summary>
        /// Frame Type
        /// </summary>
        public FrameType FrameType { get; }
        /// <summary>
        /// RTP Packet Sequence
        /// </summary>
        public ushort PacketSequence { get; }
        /// <summary>
        /// Stream ID
        /// </summary>
        public uint StreamId { get; }
        /// <summary>
        /// Raw message data
        /// </summary>
        public byte[] Data { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="AnalogDataReceivedEvent"/> class.
        /// </summary>
        private AnalogDataReceivedEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AnalogDataReceivedEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="srcId">Source Address</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="callType">Call Type (Group or Private)</param>
        /// <param name="audioFrameType">Audio Message Type</param>
        /// <param name="frameType">Frame Type</param>
        /// <param name="pktSeq">RTP Packet Sequence</param>
        /// <param name="streamId">Stream ID</param>
        /// <param name="data">Raw message data</param>
        public AnalogDataReceivedEvent(uint peerId, uint srcId, uint dstId, CallType callType, AudioFrameType audioFrameType, FrameType frameType, ushort pktSeq, uint streamId, byte[] data) : base()
        {
            this.PeerId = peerId;
            this.SrcId = srcId;
            this.DstId = dstId;
            this.CallType = callType;
            this.AudioFrameType = audioFrameType;
            this.FrameType = frameType;
            this.PacketSequence = pktSeq;
            this.StreamId = streamId;

            this.Data = new byte[data.Length];
            Buffer.BlockCopy(data, 0, Data, 0, data.Length);
        }
    } // public class AnalogDataReceivedEvent : EventArgs
    /// <summary>
    /// Event used to process incoming analog In-Call control data.
    /// </summary>
    public class AnalogInCallControlEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Destination Address
        /// </summary>
        public uint DstId { get; }
        /// <summary>
        /// In-Call Control Command
        /// </summary>
        public byte Command { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="AnalogInCallControlEvent"/> class.
        /// </summary>
        private AnalogInCallControlEvent()
        {
            /* stub */
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AnalogInCallControlEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="dstId">Destination Address</param>
        /// <param name="command">In-Call Command</param>
        public AnalogInCallControlEvent(uint peerId, uint dstId, byte command) : base()
        {
            this.PeerId = peerId;
            this.DstId = dstId;
            this.Command = command;
        }
    } // public class AnalogInCallControlEvent : EventArgs

    /// <summary>
    /// Callback used to process whether or not a peer is being ignored for traffic.
    /// </summary>
    /// <param name="peerId">Peer ID</param>
    /// <param name="srcId">Source Address</param>
    /// <param name="dstId">Destination Address</param>
    /// <param name="slot">Slot Number</param>
    /// <param name="callType">Call Type (Group or Private)</param>
    /// <param name="frameType">Frame Type</param>
    /// <param name="dataType">DMR Data Type</param>
    /// <param name="streamId">Stream ID</param>
    /// <returns>True, if peer is ignored, otherwise false.</returns>
    public delegate bool PeerIgnored(uint peerId, uint srcId, uint dstId, byte slot, CallType callType, FrameType frameType, DMRDataType dataType, uint streamId);
    /// <summary>
    /// Event when a peer connects.
    /// </summary>
    public class PeerConnectedEvent : EventArgs
    {
        /// <summary>
        /// Peer ID
        /// </summary>
        public uint PeerId { get; }
        /// <summary>
        /// Peer Information
        /// </summary>
        public PeerInformation Information { get; }

        /*
        ** Methods
        */
        /// <summary>
        /// Initializes a new instance of the <see cref="PeerConnectedEvent"/> class.
        /// </summary>
        /// <param name="peerId">Peer ID</param>
        /// <param name="peer">Peer Information</param>
        public PeerConnectedEvent(uint peerId, PeerInformation peer) : base()
        {
            this.PeerId = peerId;
            this.Information = peer;
        }
    } // public class PeerConnectedEvent : EventArgs
    
    /// <summary>
    /// Event called when a kmm key response is received
    /// </summary>
    public class KeyResponseEvent : EventArgs
    {
        /// <summary>
        /// KMM Message Id
        /// </summary>
        public byte MessageId { get; set; }

        /// <summary>
        /// <see cref="KmmModifyKey"/> instance
        /// </summary>
        public KmmModifyKey KmmKey { get; set; }

        /// <summary>
        /// Raw Data
        /// </summary>
        public byte[] Data { get; set; }

        /*
        ** Methods
        */
        public KeyResponseEvent(byte messageId, KmmModifyKey kmmKey, byte[] data) : base()
        {
            this.MessageId = messageId;
            this.KmmKey = kmmKey;
            this.Data = data;
        }
    }

    /// <summary>
    /// Event called when a radio alias sync transfer is received and reassembled.
    /// </summary>
    public class RadioAliasSyncEvent : EventArgs
    {
        /// <summary>
        /// Peer ID associated with the transfer.
        /// </summary>
        public uint PeerId { get; set; }

        /// <summary>
        /// Stream ID associated with the transfer.
        /// </summary>
        public uint StreamId { get; set; }

        /// <summary>
        /// Reassembled radio alias sync payload.
        /// </summary>
        public byte[] Data { get; set; }

        /// <summary>
        /// Length of the reassembled payload.
        /// </summary>
        public uint Length { get; set; }

        /*
        ** Methods
        */
        public RadioAliasSyncEvent(uint peerId, uint streamId, byte[] data, uint length) : base()
        {
            this.PeerId = peerId;
            this.StreamId = streamId;
            this.Data = data;
            this.Length = length;
        }
    }

    /// <summary>
    /// Event called when a requested radio alias transfer fails.
    /// </summary>
    public class RadioAliasSyncFailedEvent : EventArgs
    {
        public uint PeerId { get; }
        public uint StreamId { get; }
        public Exception Error { get; }

        public RadioAliasSyncFailedEvent(uint peerId, uint streamId, Exception error)
        {
            PeerId = peerId;
            StreamId = streamId;
            Error = error;
        }
    }

    /// <summary>
    /// Event called when a key inventory transfer is received and reassembled.
    /// </summary>
    public class KeyInventoryEvent : EventArgs
    {
        /// <summary>
        /// Peer ID associated with the transfer.
        /// </summary>
        public uint PeerId { get; set; }

        /// <summary>
        /// Stream ID associated with the transfer.
        /// </summary>
        public uint StreamId { get; set; }

        /// <summary>
        /// Reassembled key inventory payload.
        /// </summary>
        public byte[] Data { get; set; }

        /// <summary>
        /// Length of the reassembled payload.
        /// </summary>
        public uint Length { get; set; }

        /*
        ** Methods
        */
        public KeyInventoryEvent(uint peerId, uint streamId, byte[] data, uint length) : base()
        {
            this.PeerId = peerId;
            this.StreamId = streamId;
            this.Data = data;
            this.Length = length;
        }
    }

    /// <summary>
    /// This class implements some base functionality for all other FNE network classes.
    /// </summary>
    public abstract class FneBase
    {
        protected readonly string systemName = string.Empty;
        protected readonly uint peerId = 0;

        protected static Random rand = null;

        protected bool isStarted = false;

        /*
        ** Properties
        */

        /// <summary>
        /// Gets the system name for this <see cref="FneBase"/>.
        /// </summary>
        public string SystemName => systemName;

        /// <summary>
        /// Gets the peer ID for this <see cref="FneBase"/>.
        /// </summary>
        public uint PeerId => peerId;

        /// <summary>
        /// Flag indicating whether this <see cref="FneBase"/> is running.
        /// </summary>
        public bool IsStarted => isStarted;

        /// <summary>
        /// Gets/sets the interval that peers will need to ping the master.
        /// </summary>
        public int PingTime
        {
            get;
            set;
        }

        /// <summary>
        /// Get/sets the current logging level of the <see cref="FneBase"/> instance.
        /// </summary>
        public LogLevel LogLevel
        {
            get;
            set;
        }

        /// <summary>
        /// Get/sets a flag that enables dumping the raw recieved packets to the log.
        /// </summary>
        /// <remarks>This will also require the <see cref="FneBase.LogLevel"/> be set to DEBUG.</remarks>
        public bool RawPacketTrace
        {
            get;
            set;
        }

        /*
        ** Events/Callbacks
        */

        /// <summary>
        /// Callback action that handles validating a DMR call stream.
        /// </summary>
        public DMRDataValidate DMRDataValidate = null;
        /// <summary>
        /// Event action that handles processing a DMR call stream.
        /// </summary>
        public event EventHandler<DMRDataReceivedEvent> DMRDataReceived;
        /// <summary>
        /// Event action that handles processing a DMR In-Call control request.
        /// </summary>
        public event EventHandler<DMRInCallControlEvent> DMRInCallControl;

        /// <summary>
        /// Callback action that handles validating a P25 call stream.
        /// </summary>
        public P25DataValidate P25DataValidate = null;
        /// <summary>
        /// Event action that handles preprocessing a P25 call stream.
        /// </summary>
        public event EventHandler<P25DataReceivedEvent> P25DataPreprocess;
        /// <summary>
        /// Event action that handles processing a P25 call stream.
        /// </summary>
        public event EventHandler<P25DataReceivedEvent> P25DataReceived;
        /// <summary>
        /// Event action that handles processing a P25 In-Call control request.
        /// </summary>
        public event EventHandler<P25InCallControlEvent> P25InCallControl;

        /// <summary>
        /// Callback action that handles validating a NXDN call stream.
        /// </summary>
        public NXDNDataValidate NXDNDataValidate = null;
        /// <summary>
        /// Event action that handles processing a NXDN call stream.
        /// </summary>
        public event EventHandler<NXDNDataReceivedEvent> NXDNDataReceived;
        /// <summary>
        /// Event action that handles processing a NXDN In-Call control request.
        /// </summary>
        public event EventHandler<NXDNInCallControlEvent> NXDNInCallControl;

        /// <summary>
        /// Callback action that handles validating a analog call stream.
        /// </summary>
        public AnalogDataValidate AnalogDataValidate = null;
        /// <summary>
        /// Event action that handles processing a analog call stream.
        /// </summary>
        public event EventHandler<AnalogDataReceivedEvent> AnalogDataReceived;
        /// <summary>
        /// Event action that handles processing a analog In-Call control request.
        /// </summary>
        public event EventHandler<AnalogInCallControlEvent> AnalogInCallControl;

        /// <summary>
        /// Callback action that handles verifying if a peer is ignored for a call stream.
        /// </summary>
        public PeerIgnored PeerIgnored = null;
        /// <summary>
        /// Event action that handles when a peer connects.
        /// </summary>
        public event EventHandler<PeerConnectedEvent> PeerConnected;
        /// <summary>
        /// Callback action that handles when a peer disconnects.
        /// </summary>
        public Action<uint> PeerDisconnected = null;

        /// <summary>
        /// Event action thats called when a radio alias sync transfer is received.
        /// </summary>
        public event EventHandler<RadioAliasSyncEvent> RadioAliasSync;

        /// <summary>
        /// Event action called when an alias request is rejected, malformed, or disconnected.
        /// </summary>
        public event EventHandler<RadioAliasSyncFailedEvent> RadioAliasSyncFailed;

        /// <summary>
        /// Event action thats called when a key response is received
        /// </summary>
        public event EventHandler<KeyResponseEvent> KeyResponse;

        /// <summary>
        /// Event action thats called when a key inventory transfer is received.
        /// </summary>
        public event EventHandler<KeyInventoryEvent> KeyInventory;

        /// <summary>
        /// Callback action that handles internal logging.
        /// </summary>
        public Action<LogLevel, string> Logger;

        /*
        ** Methods
        */

        /// <summary>
        /// Static initializer for the <see cref="FneMaster"/> class.
        /// </summary>
        static FneBase()
        {
            int seed = 0;
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] intBytes = new byte[4];
                rng.GetBytes(intBytes);
                seed = BitConverter.ToInt32(intBytes, 0);
            }

            rand = new Random(seed);
            rand.Next();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FneBase"/> class.
        /// </summary>
        /// <param name="systemName"></param>
        /// <param name="peerId"></param>
        protected FneBase(string systemName, uint peerId)
        {
            this.systemName = systemName;
            this.peerId = peerId;

            // set a default "noop" logger
            Logger = (LogLevel level, string message) => { };
        }

        /// <summary>
        /// Starts the main execution loop for this <see cref="FneBase"/>.
        /// </summary>
        public abstract void Start();

        /// <summary>
        /// Stops the main execution loop for this <see cref="FneBase"/>.
        /// </summary>
        public abstract void Stop();

        /// <summary>
        /// Helper to generate a new stream ID.
        /// </summary>
        /// <returns></returns>
        public static uint CreateStreamID()
        {
            return (uint)rand.Next(int.MinValue, int.MaxValue);
        }

        /// <summary>
        /// Helper to just quickly generate opcode tuples (mainly for brevity).
        /// </summary>
        /// <param name="func">Function</param>
        /// <param name="subFunc">Sub-Function</param>
        /// <returns></returns>
        public static Tuple<byte, byte> CreateOpcode(byte func, byte subFunc = Constants.NET_SUBFUNC_NOP)
        {
            return new Tuple<byte, byte>(func, subFunc);
        }

        /// <summary>
        /// Helper to fire the logging action.
        /// </summary>
        /// <param name="logLevel"></param>
        /// <param name="message"></param>
        protected void Log(LogLevel logLevel, string message)
        {
            byte level = (byte)logLevel;
            if (level <= (byte)LogLevel)
                Logger(logLevel, message);
#if DEBUG || TRACE
            System.Diagnostics.Trace.WriteLine($"{logLevel} {message}");
#endif
        }

        /// <summary>
        /// Helper to read and process a FNE RTP frame.
        /// </summary>
        /// <param name="frame">Raw UDP socket frame.</param>
        /// <param name="messageLength">Length of payload message.</param>
        /// <param name="rtpHeader">RTP Header.</param>
        /// <param name="fneHeader">RTP FNE Header.</param>
        protected byte[] ReadFrame(UdpFrame frame, out int messageLength, out RtpHeader rtpHeader, out RtpFNEHeader fneHeader)
        {
            int length = frame.Message.Length;
            int headerLength = (int)(Constants.RtpHeaderLengthBytes + Constants.RtpExtensionHeaderLengthBytes + Constants.RtpFNEHeaderLengthBytes);
            messageLength = -1;
            rtpHeader = null;
            fneHeader = null;

            // read message from socket
            if (length > 0)
            {
                if (length < headerLength)
                {
                    Log(LogLevel.ERROR, $"Message received from network is malformed! " +
                        $"expected at least {headerLength} bytes, received {frame.Message.Length} bytes");
                    return null;
                }

                // decode RTP header
                rtpHeader = new RtpHeader();
                if (!rtpHeader.Decode(frame.Message))
                {
                    Log(LogLevel.ERROR, $"Invalid RTP packet received from network");
                    return null;
                }

                // ensure the RTP header has extension header (otherwise abort)
                if (!rtpHeader.Extension)
                {
                    Log(LogLevel.ERROR, "Invalid RTP header received from network");
                    return null;
                }

                // ensure payload type is correct
                if ((rtpHeader.PayloadType != Constants.DVMRtpPayloadType) &&
                    (rtpHeader.PayloadType != Constants.DVMRtpPayloadType + 1))
                {
                    Log(LogLevel.ERROR, "Invalid RTP payload type received from network");
                    return null;
                }

                // decode FNE RTP header
                fneHeader = new RtpFNEHeader();
                if (!fneHeader.Decode(frame.Message))
                {
                    Log(LogLevel.ERROR, "Invalid RTP packet received from network");
                    return null;
                }

                // copy message
                uint availableMessageLength = (uint)(length - headerLength);
                if (fneHeader.MessageLength > availableMessageLength)
                {
                    Log(LogLevel.ERROR, $"Message received from network is malformed! " +
                        $"payload length {fneHeader.MessageLength} exceeds {availableMessageLength} available bytes");
                    return null;
                }

                messageLength = (int)fneHeader.MessageLength;
                byte[] message = new byte[messageLength];
                Buffer.BlockCopy(frame.Message, headerLength, message, 0, messageLength);

                ushort calc = CRC.CreateCRC16(message, (uint)(messageLength * 8));
                if (calc != fneHeader.CRC)
                {
                    Log(LogLevel.ERROR, "Failed CRC CCITT-162 check");
                    messageLength = -1;
                    return null;
                }

                return message;
            }

            return null;
        }

        /// <summary>
        /// Helper to generate and write a FNE RTP frame.
        /// </summary>
        /// <param name="message">Payload message.</param>
        /// <param name="peerId">Peer ID.</param>
        /// <param name="ssrc">Synchronization Source ID.</param>
        /// <param name="opcode">FNE Network Opcode.</param>
        /// <param name="pktSeq">RTP Packet Sequence.</param>
        /// <param name="streamId">Stream ID.</param>
        /// <returns></returns>
        protected byte[] WriteFrame(byte[] message, uint peerId, uint ssrc, Tuple<byte, byte> opcode, ushort pktSeq, uint streamId)
        {
            byte[] buffer = new byte[message.Length + Constants.RtpHeaderLengthBytes + Constants.RtpExtensionHeaderLengthBytes + Constants.RtpFNEHeaderLengthBytes];
            FneUtils.Memset(buffer, 0, buffer.Length);

            RtpHeader header = new RtpHeader();
            header.Extension = true;
            header.PayloadType = Constants.DVMRtpPayloadType;
            header.Sequence = pktSeq;
            header.SSRC = ssrc;

            header.Encode(ref buffer);

            RtpFNEHeader fneHeader = new RtpFNEHeader();
            fneHeader.CRC = CRC.CreateCRC16(message, (uint)(message.Length * 8));
            fneHeader.StreamID = streamId;
            fneHeader.PeerID = peerId;
            fneHeader.MessageLength = (uint)message.Length;

            fneHeader.Function = opcode.Item1;
            fneHeader.SubFunction = opcode.Item2;

            fneHeader.Encode(ref buffer);

            Buffer.BlockCopy(message, 0, buffer, (int)(Constants.RtpHeaderLengthBytes + Constants.RtpExtensionHeaderLengthBytes + Constants.RtpFNEHeaderLengthBytes),
                    message.Length);

            return buffer;
        }

        /// <summary>
        /// Helper to fire the DMR data received event.
        /// </summary>
        /// <param name="e"><see cref="DMRDataReceivedEvent"/> instance</param>
        protected void FireDMRDataReceived(DMRDataReceivedEvent e)
        {
            if (DMRDataReceived != null)
                DMRDataReceived.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the DMR In-Call control event.
        /// </summary>
        /// <param name="e"><see cref=""/> instance</param>
        protected void FireDMRInCallControl(DMRInCallControlEvent e)
        {
            if (DMRInCallControl != null)
                DMRInCallControl.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the P25 data pre-process event.
        /// </summary>
        /// <param name="e"><see cref="P25DataReceivedEvent"/> instance</param>
        protected void FireP25DataPreprocess(P25DataReceivedEvent e)
        {
            if (P25DataPreprocess != null)
                P25DataPreprocess.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the P25 data received event.
        /// </summary>
        /// <param name="e"><see cref="P25DataReceivedEvent"/> instance</param>
        protected void FireP25DataReceived(P25DataReceivedEvent e)
        {
            if (P25DataReceived != null)
                P25DataReceived.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the P25 In-Call control event.
        /// </summary>
        /// <param name="e"><see cref=""/> instance</param>
        protected void FireP25InCallControl(P25InCallControlEvent e)
        {
            if (P25InCallControl != null)
                P25InCallControl.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the NXDN data received event.
        /// </summary>
        /// <param name="e"><see cref="NXDNDataReceivedEvent"/> instance</param>
        protected void FireNXDNDataReceived(NXDNDataReceivedEvent e)
        {
            if (NXDNDataReceived != null)
                NXDNDataReceived.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the NXDN In-Call control event.
        /// </summary>
        /// <param name="e"><see cref=""/> instance</param>
        protected void FireNXDNInCallControl(NXDNInCallControlEvent e)
        {
            if (NXDNInCallControl != null)
                NXDNInCallControl.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the analog data received event.
        /// </summary>
        /// <param name="e"><see cref="AnalogDataReceivedEvent"/> instance</param>
        protected void FireAnalogDataReceived(AnalogDataReceivedEvent e)
        {
            if (AnalogDataReceived != null)
                AnalogDataReceived.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the analog In-Call control event.
        /// </summary>
        /// <param name="e"><see cref=""/> instance</param>
        protected void FireAnalogInCallControl(AnalogInCallControlEvent e)
        {
            if (AnalogInCallControl != null)
                AnalogInCallControl.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the peer connected event.
        /// </summary>
        /// <param name="e"><see cref="PeerConnectedEvent"/> instance</param>
        protected void FirePeerConnected(PeerConnectedEvent e)
        {
            if (PeerConnected != null)
                PeerConnected.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the radio alias sync event.
        /// </summary>
        /// <param name="e"></param>
        protected void FireRadioAliasSync(RadioAliasSyncEvent e)
        {
            if (RadioAliasSync != null)
                RadioAliasSync.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the radio alias failure event.
        /// </summary>
        protected void FireRadioAliasSyncFailed(RadioAliasSyncFailedEvent e)
        {
            RadioAliasSyncFailed?.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the key response event
        /// </summary>
        /// <param name="e"></param>
        protected void FireKeyResponse(KeyResponseEvent e)
        {
            if (KeyResponse != null)
                KeyResponse.Invoke(this, e);
        }

        /// <summary>
        /// Helper to fire the key inventory event.
        /// </summary>
        /// <param name="e"></param>
        protected void FireKeyInventory(KeyInventoryEvent e)
        {
            if (KeyInventory != null)
                KeyInventory.Invoke(this, e);
        }
    } // public abstract class FneBase
} // namespace fnecore

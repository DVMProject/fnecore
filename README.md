# Digital Voice Modem Fixed Network Equipment

This is a library project that implements the basic communications layer for implementing DVM FNE clients (peers).

## Neighbor FNE Identity

Applications using `PeerConnectionClass.PEER_CONN_CLASS_NEIGHBOR` can set
`peer.Information.Details.MasterPeerId` before starting the connection. Use the
local FNE's `master.peerId`, not the outgoing connection's peer ID or the remote
FNE's ID. This is sent as `masterPeerId` during configuration so the receiving
FNE can identify the neighbor in its spanning tree. The default, zero, omits
the field and preserves the receiving FNE's legacy peer-ID fallback. Other
peer classes, including Console, do not send this field.

## License

This project is licensed under the AGPLv3 License - see the [LICENSE](LICENSE) file for details. Use of this project is intended, for amateur and/or educational use ONLY. Any other use is at the risk of user and all commercial purposes is strictly discouraged.


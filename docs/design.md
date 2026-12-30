# Reclaim

Build a Windows x64 recovery utility with a Blood engine. Never change the source
volume or attempt in-place repairs. A scan returns candidates. A separate export
copies selected data into new files on another disk.

## Implementation sequence

1. Test bounded reads and record decoding against generated images.
2. Walk NTFS metadata, including deleted resident and fragmented data streams.
3. Search signatures and locate possible partition starts independently of NTFS.
4. Add selective export, previews, status, filtering and a Windows interface.
5. Package and test the portable build, including negative cases.

## Safety model

Treat every byte on a disk as untrusted. Validate sizes, offsets and record
fixups. Never use a recovered name as an output path. Avoid speculative writes
to the source, mounting lost partitions or executing recovered content. Keep
results offline. An apparently intact record can point at reused or discarded
blocks. Only comparison against a known good copy establishes exact recovery.

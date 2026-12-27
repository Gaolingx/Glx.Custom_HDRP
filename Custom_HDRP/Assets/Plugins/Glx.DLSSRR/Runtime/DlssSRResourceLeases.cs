using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public readonly struct SrLeaseView
    {
        public readonly SrLeaseRequest Request;
        public readonly SrResolvedResource Resource;
        public readonly SrResourceBinding Binding;
        public readonly uint ViewProofId;
        readonly bool m_Quarantined;

        public bool IsQuarantined => m_Quarantined;

        internal SrLeaseView(in SrLeaseRequest request, in SrResolvedResource resource, in SrResourceBinding binding,
            uint viewProofId, bool quarantined)
        {
            Request = request;
            Resource = resource;
            Binding = binding;
            ViewProofId = viewProofId;
            m_Quarantined = quarantined;
        }
    }

    // Host-owned SR resource leases. Lease IDs and format/view proofs are never reused within
    // the table lifetime; quarantined entries stay bound until the host closes the fault.
    public sealed class DlssSRResourceLeaseTable
    {
        sealed class Entry
        {
            internal SrLeaseRequest Request;
            internal SrResolvedResource Resource;
            internal SrResourceBinding Binding;
            internal uint ViewProofId;
            internal bool Quarantined, Pinned;
        }

        readonly struct ViewProofKey : IEquatable<ViewProofKey>
        {
            readonly SrResourceSlot m_Slot;
            readonly uint m_LogicalDxgi, m_BackingDxgi;

            internal ViewProofKey(SrResourceSlot slot, uint logicalDxgi, uint backingDxgi)
            {
                m_Slot = slot;
                m_LogicalDxgi = logicalDxgi;
                m_BackingDxgi = backingDxgi;
            }

            public bool Equals(ViewProofKey other) =>
                m_Slot == other.m_Slot && m_LogicalDxgi == other.m_LogicalDxgi && m_BackingDxgi == other.m_BackingDxgi;

            public override bool Equals(object obj) => obj is ViewProofKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)m_Slot;
                    hash = hash * 397 ^ (int)m_LogicalDxgi;
                    return hash * 397 ^ (int)m_BackingDxgi;
                }
            }
        }

        readonly Dictionary<ulong, Entry> m_Entries = new Dictionary<ulong, Entry>();
        readonly Dictionary<ViewProofKey, uint> m_ViewProofs = new Dictionary<ViewProofKey, uint>();
        ulong m_NextLease;
        uint m_NextViewProof;

        public int Count => m_Entries.Count;

        public bool TryBind(in SrLeaseRequest request, in SrResolvedResource resource, out SrResourceBinding binding)
        {
            binding = default;
            if (!Valid(request, resource) || m_NextLease == ulong.MaxValue)
                return false;
            if (!TryRegisterViewProof(new ViewProofKey(request.Slot, resource.LogicalDxgi, resource.BackingDxgi),
                    out var viewProofId))
                return false;

            ulong leaseId = ++m_NextLease;
            var entry = new Entry
            {
                Request = request,
                Resource = resource,
                Binding = new SrResourceBinding(leaseId, resource.X, resource.Y, resource.Width, resource.Height,
                    resource.LogicalDxgi),
                ViewProofId = viewProofId
            };
            m_Entries.Add(leaseId, entry);
            binding = entry.Binding;
            return true;
        }

        public bool TryGet(ulong leaseId, out SrLeaseView view)
        {
            view = default;
            if (leaseId == 0 || !m_Entries.TryGetValue(leaseId, out var entry))
                return false;
            view = new SrLeaseView(in entry.Request, in entry.Resource, in entry.Binding, entry.ViewProofId,
                entry.Quarantined);
            return true;
        }

        internal bool TryGetPinned(ulong leaseId, out SrLeaseView view)
        {
            view = default;
            if (!m_Entries.TryGetValue(leaseId, out var entry) || !entry.Pinned || entry.Quarantined)
                return false;
            view = new SrLeaseView(in entry.Request, in entry.Resource, in entry.Binding, entry.ViewProofId, false);
            return true;
        }

        public bool TryQuarantine(ulong leaseId)
        {
            if (leaseId == 0 || !m_Entries.TryGetValue(leaseId, out var entry))
                return false;
            entry.Quarantined = true;
            return true;
        }

        public bool TryRetire(ulong leaseId)
        {
            if (!m_Entries.TryGetValue(leaseId, out var entry) || entry.Quarantined || entry.Pinned)
                return false;
            return m_Entries.Remove(leaseId);
        }

        internal bool TryPin(ulong[] leaseIds)
        {
            foreach (var id in leaseIds)
                if (!m_Entries.TryGetValue(id, out var entry) || entry.Quarantined || entry.Pinned)
                    return false;
            foreach (var id in leaseIds)
                m_Entries[id].Pinned = true;
            return true;
        }

        internal void RetirePinned(ulong[] leaseIds)
        {
            foreach (var id in leaseIds)
                m_Entries.Remove(id);
        }

        bool TryRegisterViewProof(in ViewProofKey key, out uint viewProofId)
        {
            viewProofId = 0;
            if (m_ViewProofs.TryGetValue(key, out viewProofId))
                return true;
            if (m_NextViewProof == uint.MaxValue)
                return false;
            viewProofId = ++m_NextViewProof;
            m_ViewProofs.Add(key, viewProofId);
            return true;
        }

        static bool Valid(in SrLeaseRequest request, in SrResolvedResource resource)
        {
            if (request.FrameId == 0 || request.ResourceGeneration == 0 ||
                (uint)request.Slot < (uint)SrResourceSlot.InputColor ||
                (uint)request.Slot > (uint)SrResourceSlot.BiasHint)
                return false;
            if (resource.NativeResource == IntPtr.Zero || resource.ResourceGeneration != request.ResourceGeneration)
                return false;
            if (resource.AllocationWidth == 0 || resource.AllocationHeight == 0 ||
                resource.Width == 0 || resource.Height == 0 ||
                (ulong)resource.X + resource.Width > resource.AllocationWidth ||
                (ulong)resource.Y + resource.Height > resource.AllocationHeight)
                return false;
            if (resource.LogicalDxgi == 0 || resource.LogicalDxgi == uint.MaxValue ||
                resource.BackingDxgi == 0 || resource.BackingDxgi == uint.MaxValue ||
                resource.EntryState == uint.MaxValue || (uint)resource.Lifecycle > (uint)SrResourceLifecycle.UntilPresent)
                return false;
            return request.Slot != SrResourceSlot.Exposure || (resource.Width == 1 && resource.Height == 1);
        }
    }
}

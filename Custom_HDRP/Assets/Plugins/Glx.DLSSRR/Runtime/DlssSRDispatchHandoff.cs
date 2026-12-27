using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    internal struct SrDispatchHandoff
    {
        bool m_Started, m_Observed, m_Closed, m_Quarantined;
        SrHandoff m_State;

        internal SrHandoff State => m_State;
        internal bool Quarantined => m_Quarantined;

        internal bool TryBegin()
        {
            if (m_Started || m_Closed || m_Quarantined || m_State != SrHandoff.NotHanded)
                return false;
            m_Started = true;
            m_State = SrHandoff.Unknown;
            return true;
        }

        internal bool TryObserveDispatch()
        {
            if (!m_Started || m_Observed || m_Closed || m_Quarantined || m_State == SrHandoff.NotHanded)
                return false;
            m_Observed = true;
            m_State = SrHandoff.Handed;
            return true;
        }

        internal bool TryComplete(SrHandoff proof)
        {
            if (!m_Started || m_Closed || m_Quarantined || (uint)proof > (uint)SrHandoff.Unknown)
                return false;
            if (proof == SrHandoff.NotHanded && m_State == SrHandoff.Handed)
            {
                m_Quarantined = true;
                return false;
            }
            if (proof == SrHandoff.NotHanded)
                m_Started = false;
            if (m_State != SrHandoff.Handed)
                m_State = proof;
            return true;
        }

        internal bool TryCancelFrame()
        {
            if (m_Started || m_Observed || m_Closed || m_Quarantined || m_State != SrHandoff.NotHanded)
                return false;
            m_Closed = true;
            return true;
        }
    }
}

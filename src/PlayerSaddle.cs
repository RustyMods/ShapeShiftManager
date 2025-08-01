using UnityEngine;

namespace ShapeShiftManager;

public class PlayerSaddle : MonoBehaviour, Interactable, Hoverable
{
    public string m_hoverText = "";
    public float m_maxUseRange = 10f;
    public Transform m_attachPoint = null!;
    public Vector3 m_detachOffset = new Vector3(0f, 0.5f, 0f);
    public string m_attachAnimation = "attach_chair";
    public Player m_character = null!;
    public ZNetView m_nview = null!;
    public bool m_haveValidRider;
    public float m_raiseSkillTimer;

    public void Awake()
    {
        if (m_attachPoint == null) m_attachPoint = transform;
        m_character = gameObject.GetComponentInParent<Player>();
        m_nview = m_character.GetComponent<ZNetView>();
        m_nview.Register<long>(nameof(RPC_RequestAttach), RPC_RequestAttach);
        m_nview.Register<bool>(nameof(RPC_RequestResponse), RPC_RequestResponse);
    }

    public bool IsValid() => this;

    public virtual void FixedUpdate()
    {
        if (!m_nview.IsValid()) return;
        CalculateHaveValidRider();
    }

    public bool IsLocalUser()
    {
        if (!Player.m_localPlayer) return false;
        long user = GetRider();
        return user != 0L && user == Player.m_localPlayer.GetZDOID().UserID;
    }

    public void RPC_RequestAttach(long sender, long playerID)
    {
        if (!m_nview.IsValid()) return;
        CalculateHaveValidRider();
        if (GetRider() == playerID || !HaveValidRider())
        {
            m_nview.GetZDO().Set(ZDOVars.s_user, playerID);
            m_nview.InvokeRPC(sender, nameof(RPC_RequestResponse), true);
        }
        else
        {
            m_nview.InvokeRPC(sender, nameof(RPC_RequestResponse), false);
        }
    }

    public void RPC_RequestResponse(long sender, bool granted)
    {
        if (!Player.m_localPlayer) return;
        if (granted)
        {
            if (m_attachPoint == null) return;
            Player.m_localPlayer.AttachStart(m_attachPoint, m_character.gameObject, false, false, false, m_attachAnimation, m_detachOffset, null);
        }
        else
        {
            Player.m_localPlayer.Message(MessageHud.MessageType.Center, "$msg_inuse");
        }
    }

    private bool HaveValidRider() => m_haveValidRider;

    public virtual void CalculateHaveValidRider()
    {
        m_haveValidRider = false;
        if (!ZNet.instance) return;
        long user = GetRider();
        if (user == 0L) return;
        foreach (ZDO zdo in ZNet.instance.GetAllCharacterZDOS())
        {
            if (zdo.m_uid.UserID != user) continue;
            m_haveValidRider = Vector3.Distance(zdo.GetPosition(), transform.position) < m_maxUseRange;
            break;
        }

        if (m_haveValidRider) return;
        m_nview.GetZDO().Set(ZDOVars.s_user, 0L);
    }

    private long GetRider() => m_nview == null || !m_nview.IsValid() ? 0L : m_nview.GetZDO().GetLong(ZDOVars.s_user);
    
    public virtual bool Interact(Humanoid user, bool hold, bool alt)
    {
        if (hold || !m_nview.IsValid() || !InUseDistance(user)) return false;
        if (user is not Player player) return false;
        m_nview.InvokeRPC(nameof(RPC_RequestAttach), player.GetZDOID().UserID);
        return false;
    }

    public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

    public virtual string GetHoverText()
    {
        if (!InUseDistance(Player.m_localPlayer))
            return Localization.instance.Localize("<color=#888888>$piece_toofar</color>");
        return Localization.instance.Localize(m_hoverText) + Localization.instance.Localize("\n[<color=yellow><b>$KEY_Use</b></color>] $piece_use");
    }

    private bool InUseDistance(Humanoid human) =>
        Vector3.Distance(human.transform.position, m_attachPoint.transform.position) < m_maxUseRange;

    public string GetHoverName() => Localization.instance.Localize(m_hoverText);
    
}
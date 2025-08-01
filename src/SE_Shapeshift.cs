using System;
using System.Collections.Generic;
using BepInEx;

namespace ShapeShiftManager;

public class SE_Shapeshift : SE_Stats
{
    public CreatureFormManager.CreatureForm m_data = null!;
    public EffectList m_spawnEffects = new EffectList();
    public EffectList m_doneEffects = new EffectList();
    public bool m_shifted;
    private float m_timer;
    public bool m_removeMistlandMist;
    public float m_removeMistTimer;
    public float m_countdown = 10f;
    public Func<string>? OnGetTooltip;
    public Action? OnStop;
    public bool m_showCountdown = true;
    public bool m_noSkillDrain;
    
    public override void Setup(Character character)
    {
        if (!m_shifted) m_startEffects = m_spawnEffects;
        base.Setup(character);
        m_startEffects = new EffectList();
        m_character.m_zanim.SetTrigger(m_activationAnimation);
    }

    public override void UpdateStatusEffect(float dt)
    {
        base.UpdateStatusEffect(dt);
        UpdateMistlandMist(dt);
        if (m_noSkillDrain && m_character is Player player)
        {
            player.m_timeSinceDeath = 0.0f;
        }

        if (m_shifted) return;
        m_timer += dt;
        if (m_timer < m_countdown) return;
        var transform = m_character.transform;
        m_doneEffects.Create(transform.position, transform.rotation, transform);
        m_time = 0f;
        ShapeShift();
    }

    public void UpdateMistlandMist(float dt)
    {
        m_removeMistTimer += dt;
        if (m_removeMistTimer < 10f) return;
        m_removeMistTimer = 0.0f;
        SetMist(!m_removeMistlandMist);
    }

    public void SetMist(bool enable)
    {
        if (!ParticleMist.m_instance) return;
        ParticleMist.m_instance.enabled = enable;
    }

    public override void ModifyAttack(Skills.SkillType skill, ref HitData hitData)
    {
        base.ModifyAttack(skill, ref hitData);
        if (m_character is not Player player) return;
        if (player.GetCurrentWeapon() is not { } weapon) return;
        hitData.m_damage.Add(weapon.m_shared.m_damages);
    }

    public void ShapeShift()
    {
        if (m_shifted) return;
        if (m_character != Player.m_localPlayer) return;
        bool godMode = Player.m_localPlayer.m_godMode;
        bool debugFly = Player.m_localPlayer.m_debugFly;
        bool ghostMode = Player.m_localPlayer.m_ghostMode;
        List<StatusEffect> currentStatuses = m_character.GetSEMan().GetStatusEffects();
        var newPlayer = m_data.ShapeShift();
        if (newPlayer == null) return;
        m_shifted = true;
        foreach (var effect in currentStatuses)
        {
            if (effect is SE_Shapeshift) continue;
            newPlayer.GetSEMan().AddStatusEffect(effect);
        }
        newPlayer.GetSEMan().AddStatusEffect(this);
        newPlayer.m_godMode = godMode;
        newPlayer.m_debugFly = debugFly;
        newPlayer.m_ghostMode = ghostMode;
    }

    public override void Stop()
    {
        base.Stop();
        SetMist(true);
        if (m_character != Player.m_localPlayer) return;
        OnStop?.Invoke();
        if (Player.m_localPlayer.IsDead())
        {
            CreatureFormManager.m_currentCreature = "";
            CreatureFormManager.m_currentModel = "";
            return;
        }
        
        bool godMode = Player.m_localPlayer.m_godMode;
        bool debugFly = Player.m_localPlayer.m_debugFly;
        bool ghostMode = Player.m_localPlayer.m_ghostMode;
        List<StatusEffect> currentStatuses = m_character.GetSEMan().GetStatusEffects();
        var newPlayer = CreatureFormManager.CreatureForm.Revert();
        if (newPlayer == null) return;
        foreach (var effect in currentStatuses)
        {
            if (effect is SE_Shapeshift) continue;
            newPlayer.GetSEMan().AddStatusEffect(effect);
        }
        newPlayer.m_godMode = godMode;
        newPlayer.m_debugFly = debugFly;
        newPlayer.m_ghostMode = ghostMode;
    }

    public override string GetTooltipString()
    {
        var tooltip = base.GetTooltipString();
        if (!m_data.Group.IsNullOrWhiteSpace()) tooltip += "$label_friendly " + $"<color=orange>{Helpers.PluralizeGroup(m_data.Group)}</color>\n";
        if (m_removeMistlandMist) tooltip += "$label_mist_vision\n";
        tooltip += "$label_duration: " + $"<color=orange>{GetTimeString(m_ttl)}</color>\n";
        if (OnGetTooltip != null)
        {
            string extra = OnGetTooltip.Invoke();
            tooltip += extra;
        }
        return tooltip;
    }

    public override string GetIconText()
    {
        if (!m_showCountdown) return base.GetIconText();
        return !m_shifted ? GetTimeString(m_countdown - m_timer) : base.GetIconText();
    }
}
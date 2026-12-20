// [CHOSEN, not recovered] OpenBF2 addition: the shots a demo does not carry, see the header.

#include "DemoShotEffects.h"

#include "../Objects/Fx/EffectBundle.h"
#include "../Objects/IObject.h"
#include "../Objects/IObjectTemplate.h"
#include "../Objects/IPlayer.h"
#include "../Objects/Projectiles/ProjectileCompTemplates.h"
#include "../Objects/Weapons/GenericFireArm.h"
#include "../../Core/Ids.h"
#include "../../Core/System.h"                      // WorldPref::getTickCount
#include "../../IO/Network/INetworkable.h"
#include "../../Scene/Object/PlayerManager.h"
#include "../../Scene/Object/ObjectTypes/Base/ObjectTemplateManager.h"
#include "../../Scene/Object/ObjectTypes/Game/IPlayerControlObject.h"

#include <algorithm>
#include <cstdio>
#include <list>

namespace dice {
namespace hfe {

namespace {
// A gun's round is changed in seconds; its gunner's choice is read this often.
const int gunSteps = 8;
// Full steps from a shot's fire message on, for the gun to let the round go.
const int launchSteps = 15;
// No such round flies longer.
const int longestFlight = 600;

bool earlier(const DemoShotEffect& a, const DemoShotEffect& b) { return a.tick < b.tick; }
} // namespace

DemoShotEffects::DemoShotEffects()
    : m_noting(false)
    , m_onwards(false)
    , m_notedUntil(0)
    , m_gunsIn(0)
    , m_fullUntil(-1)
    , m_fullSince(-1)
{
}

DemoShotEffects& DemoShotEffects::get()
{
    static DemoShotEffects effects;
    return effects;
}

void DemoShotEffects::clear()
{
    stopNoting();
    m_onwards = false;
    world::g_demoShotListener = 0;
    m_effects.clear();
    m_longEffect.clear();
    worldReset();
}

void DemoShotEffects::worldReset()
{
    // Rounds in the air at the end of what is noted have shown no effect yet: noted again from their shots.
    if (m_onwards && m_noting && !m_flights.empty())
    {
        m_notedUntil = m_flights.front().shotTick - 1;
        while (!m_effects.empty() && m_effects.back().tick > m_notedUntil)
            m_effects.pop_back();
    }
    m_flights.clear();
    m_guns.clear();
    m_gunsIn = 0;
    m_fullUntil = -1;
    m_fullSince = -1;
}

void DemoShotEffects::startNoting()
{
    m_effects.clear();
    m_noting = true;
    world::g_demoShotListener = this;
}

void DemoShotEffects::stopNoting()
{
    if (!m_noting)
        return;
    m_noting = false;
    world::g_demoShotListener = 0;
    std::stable_sort(m_effects.begin(), m_effects.end(), earlier);
    std::fprintf(stderr, "[DEMO] %u long effects of shots the demo does not carry\n",
                 static_cast<unsigned int>(m_effects.size()));
    std::fflush(stderr);
}

void DemoShotEffects::noteOnwards(int tick)
{
    m_onwards = true;
    m_notedUntil = tick;
    world::g_demoShotListener = this;
}

void DemoShotEffects::stepping(int tick)
{
    if (!m_onwards)
        return;
    m_noting = tick >= m_notedUntil;
    dropFlights(tick);
}

bool DemoShotEffects::leavesLongEffect(world::IObjectTemplate* projectile)
{
    if (!projectile || projectile->getClassID() != world::CID_GenericProjectileTemplate)
        return false;
    const unsigned int id = projectile->getId();
    const std::map<unsigned int, bool>::const_iterator known = m_longEffect.find(id);
    if (known != m_longEffect.end())
        return known->second;
    bool longEffect = false;
    if (projectile->getNetworkableInfo().empty())
    {
        world::DefaultDetonationCompTemplate* const detonation =
            static_cast<world::DefaultDetonationCompTemplate*>(
                projectile->getComponentFromClassID(world::CID_DefaultDetonationCompTemplate));
        if (detonation)
            longEffect = world::demoEffectParticleSeconds(world::objectTemplateManager->getTemplate(
                detonation->getEndEffectName())) > world::g_demoSeekSettleSeconds;
    }
    m_longEffect[id] = longEffect;
    return longEffect;
}

// The vehicle guns that have such a round in, each with its gunner.
void DemoShotEffects::findGuns()
{
    m_guns.clear();
    const std::list<world::IPlayer*>& players = world::playerManager->getPlayersSortedByScore();
    for (std::list<world::IPlayer*>::const_iterator it = players.begin(); it != players.end(); ++it)
    {
        world::IObject* const vehicle = (*it)->getVehicle();
        if (!vehicle || vehicle == (*it)->getDefaultVehicle())
            continue;
        io::INetworkable* const networkable = vehicle->getNetworkable();
        if (!networkable || !networkable->m_ghostActive)                     // as GameClient::stepWorld
            continue;
        world::IPlayerControlObject* const seat = static_cast<world::IPlayerControlObject*>(
            vehicle->queryInterface(world::IID_IPlayerControlObject));
        for (int slot = 0; seat && slot < 2; ++slot)
        {
            world::IObject* const weapon = seat->getActiveWeapon(slot);
            if (!weapon || !weapon->getTemplate()
                || weapon->getTemplate()->getClassID() != world::CID_GenericFireArmTemplate
                || !leavesLongEffect(static_cast<world::GenericFireArm*>(weapon)->getProjectileTemplate()))
                continue;
            Gun gun;
            gun.playerId = (*it)->getId();
            gun.weapon = weapon->getWeakPtr();
            m_guns.push_back(gun);
        }
    }
}

// The rounds that are gone.
void DemoShotEffects::dropFlights(int tick)
{
    for (size_t i = 0; i < m_flights.size();)
    {
        world::IObject* const projectile = m_flights[i].projectile.get();
        if (projectile && static_cast<world::GenericProjectile*>(projectile)->getIsActive()
            && tick - m_flights[i].shotTick < longestFlight)
            ++i;
        else
            m_flights.erase(m_flights.begin() + i);
    }
}

bool DemoShotEffects::needsFullStep(float dt, bool& fired)
{
    fired = false;
    const int tick = WorldPref::getTickCount();
    if (!m_noting)
    {
        // a round fired in the full steps that ran until now: light ones would leave it hanging
        for (size_t i = 0; m_fullSince >= 0 && i < m_effects.size() && m_effects[i].shotTick <= tick; ++i)
            if (m_effects[i].shotTick > m_fullSince && m_effects[i].tick > tick)
                return true;
        return false;
    }
    dropFlights(tick);
    if (--m_gunsIn <= 0)
    {
        m_gunsIn = gunSteps;
        findGuns();
    }
    for (size_t i = 0; i < m_guns.size(); ++i)
    {
        const world::IPlayer* const player = world::playerManager->getPlayerFromId(m_guns[i].playerId);
        if (player && m_guns[i].weapon.get()
            && (player->getFiringState() || player->getAltFiringState() || player->getFlareFiringState()))
        {
            fired = m_fullUntil < tick && m_flights.empty();
            m_fullUntil = tick + launchSteps;
        }
    }
    if (m_fullUntil >= tick || !m_flights.empty())
        return true;
    // Light steps update no object: these guns reload and take their ammunition from the stream here,
    // or the next shot would find them empty.
    for (size_t i = 0; i < m_guns.size(); ++i)
        if (world::IObject* const weapon = m_guns[i].weapon.get())
            weapon->handleUpdate(dt, 3);                                     // as ObjectManager's update
    return false;
}

void DemoShotEffects::stepped(int tickBefore, bool fullStep)
{
    if (!fullStep)
        m_fullSince = -1;
    else if (m_fullSince < 0)
        m_fullSince = tickBefore;
    if (m_onwards && m_noting)
        m_notedUntil = WorldPref::getTickCount();
    if (m_noting || m_effects.empty())
        return;
    DemoShotEffect before = m_effects.front();
    before.tick = tickBefore;
    const int tick = WorldPref::getTickCount();
    for (std::vector<DemoShotEffect>::const_iterator it =
             std::upper_bound(m_effects.begin(), m_effects.end(), before, earlier);
         it != m_effects.end() && it->tick <= tick; ++it)
        if (m_fullSince < 0 || it->shotTick <= m_fullSince)
            start(*it);
}

// As DefaultDetonationComp::playDetonationEffect starts it.
void DemoShotEffects::start(const DemoShotEffect& effect)
{
    world::IObjectTemplate* const effectTemplate =
        world::objectTemplateManager->getTemplate(effect.templateId);
    world::IObject* const object = effectTemplate ? effectTemplate->createObject() : 0;
    if (!object)
        return;
    object->setAbsoluteTransformation(effect.transform);
    object->init();
    object->handleMessage(static_cast<world::TemplateMessage>(0), 0, false);
}

void DemoShotEffects::projectileLaunched(world::IObject* projectile)
{
    if (!m_noting || !leavesLongEffect(const_cast<world::IObjectTemplate*>(projectile->getTemplate())))
        return;
    Flight flight;
    flight.projectile = projectile->getWeakPtr();
    flight.shotTick = WorldPref::getTickCount();
    m_flights.push_back(flight);
}

void DemoShotEffects::projectileEffect(world::IObject* projectile, world::IObjectTemplate* effect,
                                       const Mat4& transform)
{
    if (!m_noting || !effect)
        return;
    for (size_t i = 0; i < m_flights.size(); ++i)
        if (m_flights[i].projectile.get() == projectile)
        {
            // the water's effect instead of the round's own is a short one
            if (world::demoEffectParticleSeconds(effect) > world::g_demoSeekSettleSeconds)
            {
                DemoShotEffect noted;
                noted.shotTick = m_flights[i].shotTick;
                noted.tick = WorldPref::getTickCount();
                noted.templateId = effect->getId();
                noted.transform = transform;
                m_effects.insert(std::upper_bound(m_effects.begin(), m_effects.end(), noted, earlier), noted);
            }
            m_flights.erase(m_flights.begin() + i);
            return;
        }
}

} // namespace hfe
} // namespace dice

// [CHOSEN, not recovered] OpenBF2 addition, not in BF2.exe or the ELF: the shots a demo does not carry
// whose effect outlives the full steps of a seek.
//
// The demo is the server's stream. A projectile with networkable info comes in it, its detonation
// included; one without exists only where the client fires it, which takes full steps of the world. Of
// those, nearly all leave an effect shorter than the full steps a seek ends with
// (g_demoSeekSettleSeconds), which fire them again; the smoke round of a tank's gun leaves smoke for
// almost two minutes. The timeline pass, which reads the whole demo when it opens, notes where and when
// each of these effects began, running full steps while such a round is in the air; a seek starts the
// noted ones as its light steps go by. What a round still on the air brings after that pass is noted the
// same way the first time it is played or sought through (noteOnwards).

#ifndef GAME_DEMORECORDER_DEMOSHOTEFFECTS_H
#define GAME_DEMORECORDER_DEMOSHOTEFFECTS_H

#include <map>
#include <vector>

#include "../../Core/WeakPtr.h"
#include "../../Math/Mat4.h"
#include "../Objects/Projectiles/GenericProjectile.h"

namespace dice {
namespace hfe {

struct DemoShotEffect
{
    int shotTick;               // world ticks: the round left the gun
    int tick;                   //              its effect began
    unsigned int templateId;    // the effect
    Mat4 transform;
};

class DemoShotEffects : public world::IDemoShotListener
{
public:
    static DemoShotEffects& get();

    // A demo opened for playback: forget the last one's.
    void clear();
    // The world was reset for a rewind: no round is in the air, no full step has run.
    void worldReset();

    // The timeline pass notes the shots between these two.
    void startNoting();
    void stopNoting();
    bool noting() const { return m_noting && !m_onwards; }
    // After the pass, for a demo that still grows: every step of it from this tick on, the first time it runs.
    void noteOnwards(int tick);
    // Before each step of the demo.
    void stepping(int tick);

    // Before a step of the demo that could be a light one; true when it must be a full one: in the
    // timeline pass while such a round is fired or flies, in a seek while one fired in full steps does.
    // fired: the pass found a shot in this very step, so the gun must first point where it did.
    bool needsFullStep(float dt, bool& fired);
    // After each step of the demo: starts the noted effects that began in it, unless the step's own run
    // of full steps fired the round.
    void stepped(int tickBefore, bool fullStep);

    // IDemoShotListener
    virtual void projectileLaunched(world::IObject* projectile);
    virtual void projectileEffect(world::IObject* projectile, world::IObjectTemplate* effect,
                                  const Mat4& transform);

private:
    DemoShotEffects();

    struct Flight
    {
        WeakPtr<world::IObject> projectile;
        int shotTick;
    };
    struct Gun
    {
        int playerId;
        WeakPtr<world::IObject> weapon;
    };

    bool leavesLongEffect(world::IObjectTemplate* projectile);
    void findGuns();
    void dropFlights(int tick);
    void start(const DemoShotEffect& effect);

    std::vector<DemoShotEffect> m_effects;                          // in tick order
    std::map<unsigned int, bool> m_longEffect;                      // by projectile template id
    std::vector<Flight> m_flights;                                  // noting: rounds in the air
    std::vector<Gun> m_guns;                                        // noting: guns with such a round in
    bool m_noting;
    bool m_onwards;                                                 // m_noting goes by m_notedUntil
    int m_notedUntil;
    int m_gunsIn;                                                   // steps until m_guns is read again
    int m_fullUntil;                                                // noting: the last full step owed
    int m_fullSince;                                                // the tick the full steps run from, or -1
};

} // namespace hfe
} // namespace dice

#endif // GAME_DEMORECORDER_DEMOSHOTEFFECTS_H

// Path: [INFERRED] header for the attested Game/Objects/Fx/EffectBundle.cpp.
// BF2.exe constructor 0x6424B0 (0x1B0 bytes); ELF 0x81F9000 (0x190).
// STL/base layout differs between ports. Native members preserve ownership and ordering.
#ifndef GAME_OBJECTS_FX_EFFECTBUNDLE_H
#define GAME_OBJECTS_FX_EFFECTBUNDLE_H
#include "../Base/Bundle.h"
#include "../../../Sound/ISoundNode.h"
#include "IEffectController.h"
#include "../../../Core/WeakPtr.h"
#include <vector>

namespace dice { namespace hfe {
class ISound;
struct Plane3;
namespace geom { class IParticleSystemInstance; }
namespace world {
class EffectBundleTemplate;
extern bool g_effectsDisabled; // ; enableParticles is its inverse.
// [CHOSEN, not recovered] Set by a demo seek while it takes light steps (GameClient): every bundle
// init()ed meanwhile is added, so the seek can age it, since the light steps update no objects.
extern std::vector<WeakPtr<IObject> >* g_demoSeekNewBundles;

// [CHOSEN, not recovered] Demo seeks. The seconds (25) a seek's full steps cover before its target:
// an effect whose particles last no longer needs nothing from the time before them.
extern const float g_demoSeekSettleSeconds;
// The longest a particle of this effect lives, its child effects included; 0 for any other template.
float demoEffectParticleSeconds(IObjectTemplate* effect, int depth = 0);
// Ages a particle system with no effect left to update it: short steps while its particles are fast.
void advanceDetachedParticlesForDemoSeek(geom::IParticleSystemInstance* system, float seconds);

class EffectBundle : public Bundle, public ISoundNode, public IEffectController
{
    friend class WheelEffectBundle; // ELF 82159CE / PE 5FC6AA: direct speed/has-speed stores.
    friend class Emitter;           // PE 648603: handleUpdate reads the parent's m_fovOverride (+1AC).
public:
    explicit EffectBundle(const EffectBundleTemplate* objectTemplate);
    virtual ~EffectBundle();
    virtual void init();
    virtual void disableCachedObject();
    virtual void enableCachedObject();
    virtual void handleUpdate(float deltaTime, unsigned int flags);
    virtual void handleMessage(TemplateMessage message, IPlayer* player, bool recursive);
    virtual void overRideTimeToLive(bool enabled);
    virtual void togglePause();
    virtual const Mat4& getTransform();
    virtual const Math::Vec3* getVelocity();
    virtual void addNumEmittersPlaying();
    virtual void decNumEmittersPlaying();
    virtual IObject* getObject() const;

    void addParticleSystemInstance(geom::IParticleSystemInstance*, unsigned char viewMask);
    void removeParticleSystemInstance(geom::IParticleSystemInstance*);
    void removeInstances();
    void startEffects();
    void stopEffects();
    bool getIsFirstPerson(bool* fovOverride);
    void updateFirstPerson(bool forceThirdPerson);
    void updateEffectProperties();
    void setSpeedForAllEffects();
    void setAlphaIntensityForAllEffects(float value);
    void setEmitScaleFactorForAllEffects(float value);
    void setEmitSpeedScaleFactorForAllEffects(float value);
    void setEmitDirectionScaleFactorForAllEffects(const Vec3& value);
    void setAgeScaleFactorForAllEffects(float value);
    void setStartAgeForAllEffects(float value);
    void setCollisionPlane(const Plane3& value);
    void setPlayerForGasCloudType(IPlayer* player, int material, int gasCloudType);

    // [CHOSEN, not recovered] Demo seeks. stepForDemoSeek is the time-to-live half of handleUpdate
    // for one light step of a free bundle that has seen `lived` seconds of them; false once the
    // bundle is no concern of the seek (gone, attached to an owner, or cached). Of a bundle that
    // expires, the particle systems that play on alone past the seek's full steps go to outliving.
    // advanceForDemoSeek ages the bundle's particle systems by the given seconds, which the light
    // steps did not.
    // startForDemoSeek is handleUpdate's start-on-next-update, for any bundle the light steps meet.
    void startForDemoSeek();
    bool stepForDemoSeek(float deltaTime, float lived,
                         std::vector<geom::IParticleSystemInstance*>& outliving);
    void advanceForDemoSeek(float seconds);
    // What is left of its own lifetime, or a negative number for one that plays until it is stopped;
    // and whether it has particle systems running.
    float demoSeekSecondsLeft() const { return m_timeToLive; }
    bool demoSeekPlaying() const { return !m_instances.empty(); }

protected:
    void ageOutlivingForDemoSeek(float lived, std::vector<geom::IParticleSystemInstance*>& outliving);

    // Own fields, PE +0x15C / ELF +0x144 onward.
    bool m_startOnNextUpdate;
    bool m_keepUpdating;
    bool m_effectsPlaying;
    int m_numEmittersPlaying;
    float m_timeToLive;
    ISound* m_startSound;
    bool m_paused;
    std::vector<geom::IParticleSystemInstance*> m_instances;
    std::vector<unsigned char> m_viewMasks;
    Vec3 m_speed;
    bool m_hasSpeed;
    float m_maxAcceleration;
    bool m_overrideTimeToLive;
    float m_soundIntensity;
    bool m_fovOverride;
    bool m_firstPerson;
};
} } }
#endif

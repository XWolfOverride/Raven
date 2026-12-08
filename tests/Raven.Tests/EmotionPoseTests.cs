using Raven.Avatar;
using Raven.Behavior;
using Xunit;

namespace Raven.Tests;

public class EmotionPoseTests
{
    [Fact]
    public void Toda_emocion_tiene_pose_propia()
    {
        foreach (var e in Enum.GetValues<Emotion>())
        {
            var pose = EmotionPose.For(e.ToString().ToLowerInvariant());
            if (e != Emotion.Neutral) Assert.NotSame(EmotionPose.Neutral, pose);
        }
    }

    [Fact]
    public void Nombre_desconocido_es_neutral() => Assert.Same(EmotionPose.Neutral, EmotionPose.For("nada"));

    [Fact]
    public void Enfadada_clava_la_mirada_y_aburrida_vaga()
    {
        Assert.True(EmotionPose.For("angry").CursorFollow > EmotionPose.For("bored").CursorFollow);
        Assert.True(EmotionPose.For("bored").Wander > EmotionPose.For("angry").Wander);
    }
}

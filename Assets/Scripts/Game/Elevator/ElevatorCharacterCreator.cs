namespace LOP
{
    /// <summary>
    /// 엘리베이터의 몸 — 보통 캐릭터 몸을 만든 뒤 걷는 속도만 이 모드 값으로 맞춘다.
    /// 클라도 같은 일을 한다(내 몸 예측이 서버와 같은 속도여야 보정 떨림이 없다).
    /// </summary>
    public sealed class ElevatorCharacterCreator : ICharacterCreator
    {
        private readonly ICharacterCreator inner;
        private readonly GameFramework.World.EntityRegistry registry;

        public ElevatorCharacterCreator(ICharacterCreator inner, GameFramework.World.EntityRegistry registry)
        {
            this.inner = inner;
            this.registry = registry;
        }

        public void Create(CharacterCreationData data)
        {
            inner.Create(data);
            var entity = registry.Get(data.entityId);
            if (entity != null) LOP.Elevator.ElevatorCharacterSpeed.Apply(entity);
        }
    }
}

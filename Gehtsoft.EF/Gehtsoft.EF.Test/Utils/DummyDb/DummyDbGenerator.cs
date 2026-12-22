using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Test.Utils.DummyDb
{
    // The generator of the dummy dialect: the geometry renderers of DummyDbSpecifics moved here with the renderers
    // (Phase 9 step 4). The generator is cached by the dialect, so the flag is read at each call.
    internal sealed class DummyDbGenerator : SqlGenerator
    {
        private readonly DummyDbSpecifics mDummy;

        public DummyDbGenerator(DummyDbSpecifics specifics) : base(specifics)
        {
            mDummy = specifics;
        }

        internal override string GeometryFunction(in GeoFunctionRequest request)
            => mDummy.SupportsGeometrySpec ? RenderOgcGeometryFunction(request) : base.GeometryFunction(request);

        internal override string GeometryPredicate(in GeoPredicateRequest request)
            => mDummy.SupportsGeometrySpec ? RenderOgcGeometryPredicate(request, nativeDWithin: false) : base.GeometryPredicate(request);
    }
}

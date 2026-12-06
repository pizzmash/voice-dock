// Used only by the --portable-fixture smoke test. Keep the real desktop helper untouched.
import { connectAdapter, publishMetadata } from '../integrations/discord/metadata.mjs';
const socket=await connectAdapter();
const publisher=publishMetadata(socket);
socket.on('error',()=>publisher.close());
publisher.update([{id:'12345678',name:'Adapter test',avatar:'',speaking:true}]);
